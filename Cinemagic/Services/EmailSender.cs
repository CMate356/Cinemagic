using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Cinemagic.Services;

public class MailOptions
{
    public const string SectionName = "Mailtrap";
    public string Host { get; set; } = "sandbox.smtp.mailtrap.io";
    public int Port { get; set; } = 2525;
    public string Username { get; set; } = string.Empty; // from user-secrets, never in appsettings.json
    public string Password { get; set; } = string.Empty; // from user-secrets, never in appsettings.json
    public string FromAddress { get; set; } = "no-reply@cinemagic.ro";
    public string FromName { get; set; } = "Cinemagic";
}

public interface IEmailSender
{
    Task SendAsync(string toAddress, string subject, string htmlBody, CancellationToken ct = default);
}

/// Sends mail with MailKit through the Mailtrap SMTP inbox (B6).
public class MailtrapEmailSender(IOptions<MailOptions> options) : IEmailSender
{
    public async Task SendAsync(string toAddress, string subject, string htmlBody, CancellationToken ct = default)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Username) || string.IsNullOrWhiteSpace(o.Password))
            throw new InvalidOperationException("Mailtrap:Username / Mailtrap:Password are not configured (use dotnet user-secrets).");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
        message.To.Add(MailboxAddress.Parse(toAddress));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 10_000 };
        await client.ConnectAsync(o.Host, o.Port, SecureSocketOptions.StartTlsWhenAvailable, ct);
        await client.AuthenticateAsync(o.Username, o.Password, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
    }
}