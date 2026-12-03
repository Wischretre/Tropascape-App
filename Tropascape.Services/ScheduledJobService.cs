using System.Diagnostics;
using Tropascape.Data;

namespace Tropascape.Services;

/// <summary>
/// Background jobs that replace the web's pg_cron schedules. They run while the app is open and stop when it closes.
/// Each job logs its own failures and tries again on its next tick, so one failing job never stops the others.
/// Business dates use the Philippine date (PhilippineClock).
/// </summary>
public sealed class ScheduledJobService
{
    private const int OutboxBatchSize = 20;
    private const int MaxEmailAttempts = 5;
    private const int MaxErrorLength = 900;
    private static readonly TimeSpan PhotoRetention = TimeSpan.FromDays(7);

    private readonly ScheduledJobRepository _repository;
    private readonly SmtpEmailSender _email;
    private bool _outboxReset;

    public ScheduledJobService(ScheduledJobRepository repository, SmtpEmailSender email)
    {
        _repository = repository;
        _email = email;
    }

    /// <summary>Runs every job until the token is cancelled.</summary>
    public Task RunAsync(CancellationToken cancellationToken)
    {
        return Task.WhenAll(
            Loop("email outbox", TimeSpan.FromMinutes(5), SendOutboxAsync, cancellationToken),
            Loop("purchase order timers", TimeSpan.FromMinutes(15),
                ct => _repository.RunPurchaseOrderTimersAsync(PhilippineClock.Today(), DateTimeOffset.UtcNow, ct), cancellationToken),
            Loop("stock and collection checks", TimeSpan.FromMinutes(30),
                ct => _repository.RunStockChecksAsync(PhilippineClock.Today(), DateTimeOffset.UtcNow, ct), cancellationToken),
            Loop("receipt photo cleanup", TimeSpan.FromHours(1), CleanupReceiptPhotosAsync, cancellationToken));
    }

    private static async Task Loop(string name, TimeSpan every, Func<CancellationToken, Task> job, CancellationToken cancellationToken)
    {
        using PeriodicTimer timer = new(every);

        try
        {
            do
            {
                try
                {
                    await job(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    Trace.TraceError($"Background job '{name}' failed: {ex.Message}");
                }
            }
            while (await timer.WaitForNextTickAsync(cancellationToken));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The app is closing.
        }
    }

    /// <summary>
    /// Sends pending emails in small batches. With no SMTP settings, nothing is claimed and the emails wait in the queue.
    /// An email is marked 'sending' before it is sent, so it is never sent twice. After 5 failed attempts it is marked failed.
    /// </summary>
    private async Task SendOutboxAsync(CancellationToken cancellationToken)
    {
        if (!_outboxReset)
        {
            await _repository.ResetStuckEmailsAsync(cancellationToken);
            _outboxReset = true;
        }

        string? json = await _repository.ReadSmtpSettingsAsync(cancellationToken);
        if (json is null)
        {
            return;
        }

        SmtpSettings settings = SmtpSettings.Parse(json);
        IReadOnlyList<ScheduledJobRepository.OutboxEmail> batch = await _repository.ClaimEmailsAsync(OutboxBatchSize, cancellationToken);

        foreach (ScheduledJobRepository.OutboxEmail mail in batch)
        {
            try
            {
                await _email.SendAsync(settings, mail.To, mail.Subject, mail.Body, cancellationToken);
                await _repository.MarkEmailAsync(mail.Id, "sent", null, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                string status = mail.Attempts >= MaxEmailAttempts ? "failed" : "pending";
                await _repository.MarkEmailAsync(mail.Id, status, Truncate(ex.Message), cancellationToken);
            }
        }
    }

    /// <summary>
    /// Deletes receipt photos older than 7 days, straight from SQL Server (migration 072 retention, kept as before).
    /// The photo bytes live in the same row, so there are no files to remove.
    /// </summary>
    private async Task CleanupReceiptPhotosAsync(CancellationToken cancellationToken)
    {
        int removed = await _repository.DeleteExpiredReceiptPhotosAsync(DateTimeOffset.UtcNow - PhotoRetention, cancellationToken);
        if (removed > 0)
        {
            Trace.TraceInformation($"Deleted {removed} receipt photo(s) older than 7 days.");
        }
    }

    private static string Truncate(string text)
    {
        return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
    }
}
