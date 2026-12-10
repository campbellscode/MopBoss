using System.Net;
using System.Text;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using MimeKit;
using MopBoss.Server.Configuration;
using MopBoss.Server.Data;

namespace MopBoss.Server.Notifications;

/// <summary>What a notifier actually did. Only Delivered means an SMTP server accepted an email.</summary>
public enum DeliveryResult
{
    Delivered,

    /// <summary>Deliberately not emailed (logging notifier outside Production).</summary>
    Suppressed,
}

/// <summary>Tells Linda that a new customer inquiry arrived.</summary>
public interface IQuoteNotifier
{
    /// <param name="messageId">Stable per notification, so a resend carries the same Message-ID.</param>
    Task<DeliveryResult> NotifyAsync(QuoteRequest request, string messageId, CancellationToken cancellationToken);
}

/// <summary>
/// Used when SMTP is not configured outside Production. It sends nothing and says so:
/// the outbox row becomes Suppressed, never Sent, so a log-only run cannot be mistaken
/// for real delivery. Production refuses to start without SMTP.
/// </summary>
public class LoggingQuoteNotifier(ILogger<LoggingQuoteNotifier> logger) : IQuoteNotifier
{
    public Task<DeliveryResult> NotifyAsync(QuoteRequest request, string messageId, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "NOT EMAILED: SMTP is not configured, so inquiry {Reference} was only logged (status Suppressed).",
            request.Reference);
        return Task.FromResult(DeliveryResult.Suppressed);
    }
}

/// <summary>Emails Linda a plain-text summary of each inquiry over SMTP (MailKit).</summary>
public class SmtpQuoteNotifier(IOptions<SmtpOptions> options, IHostEnvironment environment) : IQuoteNotifier
{
    public async Task<DeliveryResult> NotifyAsync(QuoteRequest request, string messageId, CancellationToken cancellationToken)
    {
        var smtp = options.Value;
        var message = BuildMessage(request, smtp, environment.IsProduction(), messageId);

        using var client = new SmtpClient { Timeout = smtp.TimeoutSeconds * 1000 };
        var security = smtp.Security switch
        {
            SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
            SmtpSecurity.None => SecureSocketOptions.None,
            _ => SecureSocketOptions.StartTls,
        };
        await client.ConnectAsync(smtp.Host!, smtp.Port, security, cancellationToken);
        if (!string.IsNullOrEmpty(smtp.Username))
            await client.AuthenticateAsync(smtp.Username, smtp.Password ?? "", cancellationToken);
        await client.SendAsync(new SendRequest(message), cancellationToken);
        await client.DisconnectAsync(true, cancellationToken);
        return DeliveryResult.Delivered;
    }

    /// <summary>
    /// Plain text only, so nothing a customer types can become HTML. Header values are
    /// flattened to one line and addresses go through MailKit's parser.
    /// </summary>
    public static MimeMessage BuildMessage(
        QuoteRequest r, SmtpOptions smtp, bool isProduction, string messageId)
    {
        var message = new MimeMessage { MessageId = messageId };
        message.From.Add(MailboxAddress.Parse(smtp.From!));

        // Outside Production a non-local relay may only reach the configured test inbox.
        var recipient = !isProduction && !string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride)
            ? smtp.DevelopmentRecipientOverride
            : smtp.To!;
        message.To.Add(MailboxAddress.Parse(recipient));

        // Reply-To the customer only in Production. In test mail, replying would reach a
        // real or test customer from a test inbox, so it is omitted and the body says why.
        if (isProduction && !string.IsNullOrWhiteSpace(r.Email) && MailboxAddress.TryParse(r.Email, out var replyTo))
            message.ReplyTo.Add(replyTo);

        var name = OneLine(r.Name);
        var prefix = isProduction ? "" : "[TEST] ";
        message.Subject = $"{prefix}New Customer Inquiry {r.Reference}: {OneLine(r.Service)} from {name}";

        var body = new StringBuilder();
        if (!isProduction)
            body.AppendLine("TEST MESSAGE (not Production). Do not contact this customer from this email;")
                .AppendLine("Reply-To has been removed on purpose.")
                .AppendLine();
        body.AppendLine($"New Customer Inquiry from the Mop Boss website ({r.CreatedAtUtc:yyyy-MM-dd HH:mm} UTC).")
            .AppendLine($"Reference: {r.Reference}")
            .AppendLine()
            .AppendLine($"Name:              {name}")
            .AppendLine($"Phone:             {r.Phone ?? "-"}")
            .AppendLine($"Email:             {r.Email ?? "-"}")
            .AppendLine($"Preferred contact: {PreferredContactLine(r)}")
            .AppendLine($"Location:          {OneLine(r.Location ?? r.Zip ?? "-")}")
            .AppendLine($"Service:           {OneLine(r.Service)}");
        if (r.Property is null && !string.IsNullOrWhiteSpace(r.Frequency))
            body.AppendLine($"How often:         {OneLine(r.Frequency)}");
        body.AppendLine()
            .AppendLine("Message:")
            .AppendLine(string.IsNullOrWhiteSpace(r.Notes) ? "-" : r.Notes);

        // Inquiries sent through the earlier quote form keep their original details.
        if (r.Property is not null)
            body.AppendLine()
                .AppendLine("Sent through the earlier quote form:")
                .AppendLine($"Property:  {r.Property}")
                .AppendLine($"Size:      {r.Bedrooms} bed, {r.Bathrooms} bath, {r.SquareFeet}")
                .AppendLine($"Frequency: {r.Frequency}");

        body.AppendLine()
            .AppendLine("No price or appointment has been offered. Get in touch to arrange a walkthrough.");

        message.Body = new TextPart("plain") { Text = body.ToString() };
        return message;
    }

    private static string PreferredContactLine(QuoteRequest r) => r.PreferredContact switch
    {
        ContactMethods.Call => $"Call {r.Phone}",
        ContactMethods.Text => $"Text {r.Phone}",
        ContactMethods.Email => $"Email {r.Email}",
        _ => "Not stated",
    };

    private static string OneLine(string value) =>
        string.Join(' ', value.Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
}
