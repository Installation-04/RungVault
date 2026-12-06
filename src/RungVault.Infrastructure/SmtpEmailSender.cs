using System.Net;
using System.Net.Mail;
using RungVault.Application;

namespace RungVault.Infrastructure;

public sealed class SmtpOptions
{
    public string? Host { get; init; }
    public int Port { get; init; } = 587;
    public bool UseSsl { get; init; } = true;
    public string? User { get; init; }
    /// <summary>Provide through configuration or environment, never in the repository.</summary>
    public string? Password { get; init; }
    public string From { get; init; } = "rungvault@localhost";
}

public sealed class SmtpEmailSender(SmtpOptions o) : IEmailSender
{
    public bool Enabled => !string.IsNullOrWhiteSpace(o.Host);

    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (!Enabled) return;
        using var client = new SmtpClient(o.Host!, o.Port) { EnableSsl = o.UseSsl, Timeout = 15000 };
        if (!string.IsNullOrWhiteSpace(o.User)) client.Credentials = new NetworkCredential(o.User, o.Password);
        using var msg = new MailMessage(o.From, to, subject, body);
        await client.SendMailAsync(msg, ct);
    }
}
