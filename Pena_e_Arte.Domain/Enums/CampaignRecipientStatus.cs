namespace Pena_e_Arte.Domain.Enums;

/// <summary>
/// CMP3 (RUN6): where one campaign email stands. The row is written as <see cref="Sending"/> in its own save before
/// the email provider is called (the claim), then becomes <see cref="Sent"/> or <see cref="Failed"/>. A re-run skips
/// Sending, Sent and Unknown rows and tries Failed ones again. A Sending row older than an hour (the run stopped
/// between the claim and the result) becomes <see cref="Unknown"/> and is never sent again: marketing email is
/// at-most-once. Stored as a string; rows from before CMP3 were all written after a successful send, so they read Sent.
/// </summary>
public enum CampaignRecipientStatus
{
    Sent,
    Sending,
    Failed,
    Unknown
}
