using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using MimeKit.Utils;

namespace LuxMap.Modules.Identity.Accounts;

/// <summary>One message to one recipient: plain text, plus an HTML version when there is one.</summary>
/// <param name="Body">The plain-text version, always present: what a client without HTML shows.</param>
public sealed record EmailMessage(string ToAddress, string ToName, string Subject, string Body, string? HtmlBody = null)
{
    public IReadOnlyList<EmailAttachment> Attachments { get; init; } = [];
    public string? ReplyToAddress { get; init; }
    public string? MessageId { get; init; }
}

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>Sends account mail. Replaced by a recording fake in the tests; nothing else implements it.</summary>
public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct);
}

/// <summary>SMTP through MailKit (D-4): <c>System.Net.Mail.SmtpClient</c> is not recommended for new code.</summary>
public sealed class SmtpEmailSender(EmailOptions options) : IEmailSender
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var mime = ToMime(message, options);

        using var client = new SmtpClient();

        // 465 is TLS from the first byte; anything else upgrades with STARTTLS. A server that takes a
        // login must do one or the other — "STARTTLS when available" would let a downgrade expose it.
        var security = !options.RequiresTls ? SecureSocketOptions.None
            : options.Port == 465 ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;

        await client.ConnectAsync(options.Host, options.Port, security, ct);
        if (options is { Username: { } username, Password: { } password })
        {
            await client.AuthenticateAsync(username, password, ct);
        }

        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(quit: true, ct);
    }

    /// <summary>
    /// The plain-text alternative comes first. HTML with a logo is grouped with its image in multipart/related.
    /// </summary>
    public static MimeMessage ToMime(EmailMessage message, EmailOptions options)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(options.FromName, options.FromAddress));
        mime.To.Add(new MailboxAddress(message.ToName, message.ToAddress));
        if (message.ReplyToAddress is { } address)
            mime.ReplyTo.Add(new MailboxAddress(string.Empty, address));
        mime.Subject = message.Subject;
        if (message.MessageId is { } messageId) mime.MessageId = messageId;
        var body = new BodyBuilder { TextBody = message.Body, HtmlBody = message.HtmlBody };
        if (message.HtmlBody is { } html && html.Contains(AccountMailTemplate.LogoSourceAttribute, StringComparison.Ordinal))
        {
            using var logo = typeof(SmtpEmailSender).Assembly.GetManifestResourceStream("LuxMap.Branding.Icon.png")
                ?? throw new InvalidOperationException("The LuxMap mail icon is missing from the assembly.");
            var image = body.LinkedResources.Add("luxmap-icon.png", logo, new ContentType("image", "png"));
            image.ContentId = MimeUtils.GenerateMessageId("luxmap.invalid");
            body.HtmlBody = html.Replace(AccountMailTemplate.LogoSourceAttribute, $"src=\"cid:{image.ContentId}\"", StringComparison.Ordinal);
        }
        foreach (var file in message.Attachments)
            body.Attachments.Add(file.FileName, file.Content, ContentType.Parse(file.ContentType));
        mime.Body = body.ToMessageBody();
        return mime;
    }
}
