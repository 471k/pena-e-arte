namespace Pena_e_Arte.Domain.Interfaces;

public interface INotificationService
{
    Task SendEmailAsync(string to, string subject, string body, CancellationToken ct = default);

    /// <summary>Send an email with a Reply-To address (e.g. a contact-form submitter's email so a
    /// reply goes back to them, not to the platform From address).</summary>
    Task SendEmailAsync(string to, string subject, string body, string? replyTo, CancellationToken ct = default);

    /// <summary>
    /// OPT2: a studio's marketing campaign email. The only kind that carries the RFC 8058 one-click unsubscribe
    /// headers (<c>List-Unsubscribe: &lt;url&gt;</c> and <c>List-Unsubscribe-Post: List-Unsubscribe=One-Click</c>).
    /// Transactional email (confirmations, receipts, cancellations, reminders) goes through
    /// <see cref="SendEmailAsync(string, string, string, CancellationToken)"/> and carries neither.
    /// </summary>
    Task SendCampaignEmailAsync(
        string to, string subject, string body, string oneClickUnsubscribeUrl, CancellationToken ct = default);

    Task SendSmsAsync(string to, string body, CancellationToken ct = default);
}
