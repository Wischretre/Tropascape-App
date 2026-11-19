using Tropascape.Data;

namespace Tropascape.Services;

/// <summary>
/// The result of a sign-in attempt. Message is plain text that can be shown to the user.
/// </summary>
public sealed record AuthResult(bool Succeeded, string Message);

/// <summary>
/// Signs users in and out. Only an active account gets a session.
/// </summary>
public sealed class AuthService
{
    public const string StatusCheckFailedMessage = "Could not confirm your account. Try again.";
    public const string DeactivatedMessage = "This account is deactivated. Contact the CEO.";
    public const string MissingFieldsMessage = "Enter your email and password.";
    public const string InvalidCredentialsMessage = "Wrong email or password.";

    private readonly AuthRepository _auth;
    private readonly AccountRepository _account;
    private readonly SessionService _session;

    public AuthService(AuthRepository auth, AccountRepository account, SessionService session)
    {
        _auth = auth;
        _account = account;
        _session = session;
    }

    public async Task<AuthResult> SignInAsync(string email, string password)
    {
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return new AuthResult(false, MissingFieldsMessage);
        }

        Tropascape.Domain.Models.UserSession? session;

        try
        {
            session = await _auth.SignInAsync(email.Trim(), password);
        }
        catch (DataAccessException ex)
        {
            return new AuthResult(false, ex.Message);
        }

        if (session is null)
        {
            return new AuthResult(false, InvalidCredentialsMessage);
        }

        string? status;

        try
        {
            status = await _account.GetAccountStatusAsync(session.UserId);
        }
        catch (DataAccessException)
        {
            return new AuthResult(false, StatusCheckFailedMessage);
        }

        if (!string.Equals(status, AccountRepository.ActiveStatus, StringComparison.Ordinal))
        {
            return new AuthResult(false, DeactivatedMessage);
        }

        (string FullName, string RoleName)? summary;

        try
        {
            summary = await _account.GetProfileSummaryAsync(session.UserId);
        }
        catch (DataAccessException)
        {
            return new AuthResult(false, StatusCheckFailedMessage);
        }

        Tropascape.Domain.Models.UserSession signedIn = new()
        {
            UserId = session.UserId,
            Email = session.Email,
            DisplayName = summary?.FullName ?? string.Empty,
            RoleName = summary?.RoleName ?? string.Empty,
        };

        _session.Start(signedIn);
        return new AuthResult(true, "Signed in.");
    }

    public async Task SignOutAsync()
    {
        await _auth.SignOutAsync();
        _session.Clear();
    }
}
