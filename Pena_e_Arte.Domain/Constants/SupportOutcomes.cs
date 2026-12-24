namespace Pena_e_Arte.Domain.Constants;

/// <summary>What became of a message to the assistant (<c>SupportMessage.Outcome</c>).</summary>
public static class SupportOutcomes
{
    public const string Answered = "answered";
    public const string NoAnswer = "no-answer";
    public const string Escalated = "escalated";
    public const string QuotaBlocked = "quota-blocked";
    public const string FixedReply = "fixed-reply";
}
