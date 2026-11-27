using System.Threading.Channels;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;
using MopBoss.Server.Configuration;

namespace MopBoss.Server.Admin;

public enum AccountEmailKind { AccountSetup, PasswordReset, PasswordChanged }

/// <summary>A security email to a Command Center account holder. Never a customer, never Linda's request inbox.</summary>
public sealed record AccountEmail(AccountEmailKind Kind, string To, string DisplayName, string? Link);

public interface IAccountEmailSender
{
    Task SendAsync(AccountEmail email, CancellationToken cancellationToken);
}

/// <summary>
/// Account emails are queued in memory and sent in the background, so a request takes the
/// same time whether or not an account exists (no timing hint), and a slow mail server never
/// holds a sign-in page open. They are separate from the quote-notification outbox on purpose:
/// different recipients, templates and retry needs. A lost email (process restart) is simply
/// requested again by the user.
/// </summary>
public sealed class AccountEmailQueue
{
    private readonly Channel<AccountEmail> _channel =
        Channel.CreateBounded<AccountEmail>(new BoundedChannelOptions(100) { FullMode = BoundedChannelFullMode.DropWrite });

    public bool Enqueue(AccountEmail email) => _channel.Writer.TryWrite(email);
    public ChannelReader<AccountEmail> Reader => _channel.Reader;
}

public sealed class AccountEmailWorker(AccountEmailQueue queue, IServiceScopeFactory scopes, ILogger<AccountEmailWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var email in queue.Reader.ReadAllAsync(stoppingToken))
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    await scope.ServiceProvider.GetRequiredService<IAccountEmailSender>().SendAsync(email, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // No address, link or message text in the log.
                    logger.LogError("Account email ({Kind}) could not be sent: {Error}.", email.Kind, ex.GetType().Name);
                }
            }
        }
        catch (OperationCanceledException) { }
    }
}

public static class AccountEmailTemplates
{
    public const string Product = "Mop Boss Command Center";

    public static (string Subject, string Body) Render(AccountEmail e, int linkMinutes, bool isProduction)
    {
        var prefix = isProduction ? "" : "[TEST] ";
        var name = string.IsNullOrWhiteSpace(e.DisplayName) ? "there" : e.DisplayName.Split(' ')[0];
        var footer =
            $"\n\nThis is an automatic security email from the {Product}. It is not about a customer request." +
            "\nMop Boss will never ask for your password or your sign-in codes by email, text or phone.";
        return e.Kind switch
        {
            AccountEmailKind.AccountSetup => (
                $"{prefix}Set up your {Product} account",
                $"Hi {name},\n\nAn account has been created for you in the {Product}.\n\n" +
                $"Set your password here (the link works once, for {linkMinutes} minutes):\n{e.Link}\n\n" +
                "Then you'll set up two-step sign-in with an authenticator app on your phone.\n\n" +
                "If you weren't expecting this, you can ignore this email." + footer),
            AccountEmailKind.PasswordReset => (
                $"{prefix}Reset your {Product} password",
                $"Hi {name},\n\nSomeone asked to reset the password for your {Product} account.\n\n" +
                $"Choose a new password here (the link works once, for {linkMinutes} minutes):\n{e.Link}\n\n" +
                "You'll still need your authenticator app (or a recovery code) to sign in afterwards.\n\n" +
                "If this wasn't you, ignore this email: your password stays the same." + footer),
            AccountEmailKind.PasswordChanged => (
                $"{prefix}Your {Product} password was changed",
                $"Hi {name},\n\nThe password for your {Product} account was just changed, and other devices " +
                "were signed out.\n\nIf this wasn't you, reset your password straight away from the sign-in page " +
                "and contact whoever looks after your website." + footer),
            _ => throw new ArgumentOutOfRangeException(nameof(e)),
        };
    }
}

/// <summary>Sends account emails over the same SMTP account as request alerts, with its own templates.</summary>
public sealed class SmtpAccountEmailSender(IOptions<SmtpOptions> smtpOptions, IOptions<AdminOptions> adminOptions, IHostEnvironment env)
    : IAccountEmailSender
{
    public async Task SendAsync(AccountEmail email, CancellationToken cancellationToken)
    {
        var smtp = smtpOptions.Value;
        var isProduction = env.IsProduction();
        var (subject, body) = AccountEmailTemplates.Render(email, adminOptions.Value.LinkLifetimeMinutes, isProduction);

        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(smtp.From!));
        // Outside Production a non-local relay may only reach the test inbox (validated at startup).
        var to = !isProduction && !string.IsNullOrWhiteSpace(smtp.DevelopmentRecipientOverride) ? smtp.DevelopmentRecipientOverride : email.To;
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Headers.Add("Auto-Submitted", "auto-generated");
        message.Body = new TextPart("plain") { Text = body };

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
    }
}

/// <summary>Without SMTP (development only) account emails are not sent. Links are never logged.</summary>
public sealed class LoggingAccountEmailSender(ILogger<LoggingAccountEmailSender> logger) : IAccountEmailSender
{
    public Task SendAsync(AccountEmail email, CancellationToken cancellationToken)
    {
        logger.LogWarning(
            "Account email ({Kind}) NOT sent: SMTP is not configured. Use a local capture service " +
            "(smtp4dev or Mailpit) to receive setup and reset emails in development.", email.Kind);
        return Task.CompletedTask;
    }
}
