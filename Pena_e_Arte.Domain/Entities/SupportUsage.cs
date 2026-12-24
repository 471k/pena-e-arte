namespace Pena_e_Arte.Domain.Entities;

/// <summary>How many AI answers one pool has used in one month. The pools are <c>studio:&lt;id&gt;</c>,
/// <c>user:&lt;id&gt;</c> and <c>clients</c>; visitors are counted by day in Redis.</summary>
public class SupportQuotaUsage
{
    public string PoolKey { get; init; } = string.Empty;

    /// <summary>The UTC month, "2026-12".</summary>
    public string Period { get; init; } = string.Empty;
    public int Count { get; init; }
}

/// <summary>A UTC day's figures for one audience. Counts only, no text and no ids, so it is kept when the chats go.</summary>
public class SupportDailyStat
{
    public DateOnly Date { get; init; }
    public string Audience { get; init; } = string.Empty;
    public int Conversations { get; init; }
    public int Answered { get; init; }
    public int NoAnswer { get; init; }
    public int Escalated { get; init; }
    public int QuotaBlocked { get; init; }
    public int FixedReplies { get; init; }
    public int Helpful { get; init; }
    public int NotHelpful { get; init; }
    public int ModelCalls { get; init; }
    public int FailedCalls { get; init; }
    public long InputTokens { get; init; }
    public long OutputTokens { get; init; }
    public long CacheReadTokens { get; init; }
    public long CacheWriteTokens { get; init; }
    public decimal CostUsd { get; init; }
}
