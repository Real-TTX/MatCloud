using MailKit.Net.Smtp;
using MailKit.Security;
using MatPlatform;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using MimeKit;

namespace MatCloud.Core.Business;

/// <summary>How the connection to the mail server is secured: none, STARTTLS on the plain port, or TLS from the first byte.</summary>
public enum MailSecurity
{
    None,
    StartTls,
    Tls,
}

/// <summary>
/// The mail server the cloud sends through, and its sender address. <see cref="Fixed"/>: it comes from MatSMTP (<c>mail.smtp</c>, the <c>MATSMTP_*</c>
/// variables of a broker), so the own settings of the administration are not used.
/// </summary>
public sealed record MailServer(string Host, int Port, MailSecurity Security, string? UserName, string? Password, string SenderAddress, bool Fixed);

/// <summary>Hands a finished mail to a mail server. The app uses SMTP (<see cref="SmtpMailTransport"/>); the tests a transport that keeps the mails.</summary>
public interface IMailTransport
{
    Task SendAsync(MailServer server, MimeMessage message, CancellationToken ct);
}

/// <summary>SMTP with MailKit: one connection per mail (an app sends few), 30 seconds at most.</summary>
public sealed class SmtpMailTransport : IMailTransport
{
    public async Task SendAsync(MailServer server, MimeMessage message, CancellationToken ct)
    {
        using var smtp = new SmtpClient { Timeout = 30_000 };
        var security = server.Security switch
        {
            MailSecurity.Tls => SecureSocketOptions.SslOnConnect,
            MailSecurity.StartTls => SecureSocketOptions.StartTls,
            _ => SecureSocketOptions.None,
        };
        await smtp.ConnectAsync(server.Host, server.Port, security, ct);
        if (!string.IsNullOrEmpty(server.UserName))
        {
            await smtp.AuthenticateAsync(server.UserName, server.Password ?? string.Empty, ct);
        }

        await smtp.SendAsync(message, ct);
        await smtp.DisconnectAsync(true, ct);
    }
}

/// <summary>
/// What the mail of the cloud needs from the host, as one singleton: the transport, MatSMTP's variables (read once at start-up) and the protector of the
/// password of the own settings.
/// </summary>
public sealed class MailSetup(IMailTransport transport, IConfiguration configuration, IDataProtectionProvider protection)
{
    public IMailTransport Transport { get; } = transport;

    /// <summary>MatSMTP, when a broker bound <c>mail.smtp</c> (<see cref="MatSmtpSettings.IsConfigured"/>).</summary>
    public MatSmtpSettings Smtp { get; } = MatSmtpSettings.From(configuration);

    public IDataProtector Protector { get; } = protection.CreateProtector("MatCloud.Mail.Password");
}
