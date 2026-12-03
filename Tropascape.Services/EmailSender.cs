using System.Net;
using System.Net.Mail;
using System.Text.Json;

namespace Tropascape.Services;

/// <summary>
/// SMTP settings, read from the 'smtp' row of system_settings (JSON: host, port, username, from, enableSsl).
/// The password is never stored in the database or in source. It comes from the TROPASCAPE_SMTP_PASSWORD environment variable.
/// </summary>
public sealed record SmtpSettings(string Host, int Port, string Username, string From, bool EnableSsl)
{
    public static SmtpSettings Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;

        string host = ReadText(root, "host");
        string from = ReadText(root, "from");

        if (host.Length == 0 || from.Length == 0)
        {
            throw new ServiceException("SMTP settings need a host and a from address.");
        }

        int port = root.TryGetProperty("port", out JsonElement portElement) && portElement.TryGetInt32(out int value)
            ? value
            : 587;

        bool enableSsl = !root.TryGetProperty("enableSsl", out JsonElement sslElement)
            || sslElement.ValueKind != JsonValueKind.False;

        return new SmtpSettings(host, port, ReadText(root, "username"), from, enableSsl);
    }

    private static string ReadText(JsonElement root, string name)
    {
        return root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? (element.GetString() ?? string.Empty).Trim()
            : string.Empty;
    }
}

/// <summary>Sends one plain-text email over SMTP.</summary>
public sealed class SmtpEmailSender
{
    public const string PasswordVariable = "TROPASCAPE_SMTP_PASSWORD";

    public async Task SendAsync(SmtpSettings settings, string to, string subject, string body, CancellationToken cancellationToken)
    {
        using MailMessage message = new(settings.From, to, subject, body);
        using SmtpClient client = new(settings.Host, settings.Port)
        {
            EnableSsl = settings.EnableSsl,
            Timeout = 30_000,
        };

        if (settings.Username.Length > 0)
        {
            string password = Environment.GetEnvironmentVariable(PasswordVariable) ?? string.Empty;
            client.Credentials = new NetworkCredential(settings.Username, password);
        }

        await client.SendMailAsync(message, cancellationToken);
    }
}
