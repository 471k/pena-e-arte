namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>The day's figures: counts and cost, no text and no ids.</summary>
public interface ISupportFigures
{
    /// <summary>What the assistant has cost in the UTC month of <paramref name="day"/>, in US dollars.</summary>
    Task<decimal> MonthCostAsync(DateOnly day, CancellationToken ct);

    /// <summary>Adds to a day's row, in one step that two requests at once can't lose.</summary>
    Task AddAsync(DateOnly day, string audience, SupportFigureChange change, CancellationToken ct);
}

public sealed record SupportFigureChange
{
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
    public SupportTokens Tokens { get; init; } = SupportTokens.None;
    public decimal CostUsd { get; init; }
}
