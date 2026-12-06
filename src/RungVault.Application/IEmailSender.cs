namespace RungVault.Application;

/// <summary>Optional e-mail delivery. When SMTP is not configured nothing is sent and nothing leaves the machine.</summary>
public interface IEmailSender
{
    bool Enabled { get; }
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}
