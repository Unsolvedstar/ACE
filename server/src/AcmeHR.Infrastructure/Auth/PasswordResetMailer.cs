using System.Net;
using System.Net.Mail;
using AcmeHR.Application.Auth;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace AcmeHR.Infrastructure.Auth;

public class PasswordResetMailer(IOptions<EmailSettings> options, ILogger<PasswordResetMailer> logger) : IPasswordResetMailer
{
    private readonly EmailSettings _settings = options.Value;

    public bool CanSend => _settings is { Host.Length: > 0, From.Length: > 0, PortalUrl.Length: > 0 };

    public void SendLinkInBackground(string email, string token) => _ = Task.Run(() => SendLinkAsync(email, token));

    private async Task SendLinkAsync(string email, string token)
    {
        var link = $"{_settings.PortalUrl.TrimEnd('/')}/reset-password"
            + $"?email={Uri.EscapeDataString(email)}&token={Uri.EscapeDataString(token)}";

        var text = $"""
            Hello,

            Someone asked for a new password for your AcmeHR account. To choose one, open this link within a day:

            {link}

            If that wasn't you, you don't have to do anything. Your password stays as it is.
            """;

        try
        {
            using var client = new SmtpClient(_settings.Host, _settings.Port) { EnableSsl = _settings.UseTls };
            if (!string.IsNullOrEmpty(_settings.User))
            {
                client.Credentials = new NetworkCredential(_settings.User, _settings.Password);
            }

            using var message = new MailMessage(_settings.From, email, "Choose a new password for AcmeHR", text);
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await client.SendMailAsync(message, timeout.Token);
        }
        catch (Exception ex)
        {
            // Nobody is waiting for this any more, so the log is the only place to see that it failed.
            logger.LogError(ex, "The email with a password reset link could not be sent.");
        }
    }
}
