using System.Net;
using System.Net.Mail;
using PcAgent.Core;

namespace PcAgent.App;

/// <summary>
/// Owner-SMTP email sender for direct-mode OTP (no relay). Config comes
/// from local app settings; the SMTP password is DPAPI-protected on disk
/// and only ever typed into this app. Fail closed when unconfigured.
/// Windows-runtime behaviour is untested until the live PC test.
/// </summary>
public sealed class SmtpEmailSender : IEmailSender, IHealthAlertEmailSender
{
    private readonly Func<AgentSettings> _settings;
    private readonly Func<string?> _password;

    public SmtpEmailSender(Func<AgentSettings> settings, Func<string?> password)
    {
        _settings = settings;
        _password = password;
    }

    public bool IsConfigured
    {
        get
        {
            var s = _settings();
            return !string.IsNullOrWhiteSpace(s.SmtpHost) &&
                   EmailUtil.IsValid(s.SmtpFrom);
        }
    }

    public async Task SendOtpAsync(string toEmail, string code,
        CancellationToken ct = default)
    {
        var s = _settings();
        if (!IsConfigured)
            throw new InvalidOperationException("SMTP set nahi hai.");
        using var message = new MailMessage(s.SmtpFrom, toEmail)
        {
            Subject = OtpEmailText.Subject,
            Body = OtpEmailText.Body(code),
        };
        using var client = new SmtpClient(s.SmtpHost, s.SmtpPort)
        {
            EnableSsl = s.SmtpUseSsl,
            Timeout = 30000,
        };
        var password = _password();
        if (!string.IsNullOrWhiteSpace(s.SmtpUsername) && password is not null)
            client.Credentials = new NetworkCredential(s.SmtpUsername, password);
        await client.SendMailAsync(message, ct).ConfigureAwait(false);
    }

    /// <summary>Health alert email (same owner SMTP, fail-closed).</summary>
    public async Task SendHealthAlertAsync(string toEmail, string subject,
        string body, CancellationToken ct = default)
    {
        var s = _settings();
        if (!IsConfigured)
            throw new InvalidOperationException("SMTP set nahi hai.");
        using var message = new MailMessage(s.SmtpFrom, toEmail)
        {
            Subject = subject,
            Body = body,
        };
        using var client = new SmtpClient(s.SmtpHost, s.SmtpPort)
        {
            EnableSsl = s.SmtpUseSsl,
            Timeout = 30000,
        };
        var password = _password();
        if (!string.IsNullOrWhiteSpace(s.SmtpUsername) && password is not null)
            client.Credentials = new NetworkCredential(s.SmtpUsername, password);
        await client.SendMailAsync(message, ct).ConfigureAwait(false);
    }
}
