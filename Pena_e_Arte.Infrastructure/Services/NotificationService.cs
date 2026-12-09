using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Interfaces;
using Resend;
using Twilio.Rest.Api.V2010.Account;
using Twilio.Types;

namespace Pena_e_Arte.Infrastructure.Services;

public class NotificationService(
    IConfiguration configuration,
    IResend resend,
    ILogger<NotificationService> logger) : INotificationService
{
    public Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default) =>
        SendEmailAsync(to, subject, body, replyTo: null, ct);

    public async Task SendEmailAsync(
        string to, string subject, string body, string? replyTo, CancellationToken ct = default)
    {
        EmailMessage message = BuildMessage(to, subject, body);
        if (!string.IsNullOrWhiteSpace(replyTo))
            message.ReplyTo = replyTo;

        await SendAsync(message, ct);
    }

    /// <summary>OPT2: RFC 8058 one-click unsubscribe (the Gmail/Yahoo bulk-sender rule). Only campaign email gets
    /// these two headers; a transactional email never does.</summary>
    public async Task SendCampaignEmailAsync(
        string to, string subject, string body, string oneClickUnsubscribeUrl, CancellationToken ct = default)
    {
        EmailMessage message = BuildMessage(to, subject, body);
        message.Headers = new Dictionary<string, string>
        {
            ["List-Unsubscribe"] = $"<{oneClickUnsubscribeUrl}>",
            ["List-Unsubscribe-Post"] = "List-Unsubscribe=One-Click",
        };

        await SendAsync(message, ct);
    }

    private EmailMessage BuildMessage(string to, string subject, string body)
    {
        EmailMessage message = new()
        {
            From = $"{configuration["Resend:FromName"] ?? "TattooOS"} <{configuration["Resend:FromAddress"]}>",
            Subject = subject,
            HtmlBody = body,
            TextBody = EmailPlainText.FromHtml(body),
        };
        message.To.Add(to);
        return message;
    }

    private async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        ResendResponse<Guid> response = await resend.EmailSendAsync(message, ct);

        // No subject here: subjects can carry personal data ("New booking request from <client>"),
        // and logs must never hold PII (CLAUDE.md rule 3). The Resend id finds the email if needed.
        logger.LogInformation("Email sent id {@EmailId}", response.Content);
    }

    public async Task SendSmsAsync(string to, string body, CancellationToken ct = default)
    {
        // The single choke point every SMS in the app goes through (reminders, confirmations, payment
        // notices), so one check covers them all. See SmsRecipientPolicy.
        if (!SmsRecipientPolicy.IsAllowed(configuration, to))
        {
            logger.LogWarning("SMS blocked: recipient is not on this environment's allow-list");
            throw new SmsRecipientNotAllowedException();
        }

        MessageResource message = await MessageResource.CreateAsync(
            body: body,
            from: new PhoneNumber(configuration["Twilio:FromNumber"]!),
            to: new PhoneNumber(to));

        logger.LogInformation("SMS sent SID {@MessageSid}", message.Sid);
    }
}
