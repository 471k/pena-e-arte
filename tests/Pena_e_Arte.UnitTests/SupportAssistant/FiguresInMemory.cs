using Pena_e_Arte.Application.SupportAssistant;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>The day's figures without a database.</summary>
internal sealed class FiguresInMemory : ISupportFigures
{
    public List<(DateOnly Day, string Audience, SupportFigureChange Change)> Added { get; } = [];

    public SupportFigureChange Total => Added.Select(a => a.Change).Aggregate(new SupportFigureChange(), (sum, c) => sum with
    {
        Conversations = sum.Conversations + c.Conversations,
        Answered = sum.Answered + c.Answered,
        NoAnswer = sum.NoAnswer + c.NoAnswer,
        Helpful = sum.Helpful + c.Helpful,
        NotHelpful = sum.NotHelpful + c.NotHelpful,
        ModelCalls = sum.ModelCalls + c.ModelCalls,
        FailedCalls = sum.FailedCalls + c.FailedCalls,
        CostUsd = sum.CostUsd + c.CostUsd,
    });

    public Task<decimal> MonthCostAsync(DateOnly day, CancellationToken ct) =>
        Task.FromResult(Added.Where(a => a.Day.Year == day.Year && a.Day.Month == day.Month).Sum(a => a.Change.CostUsd));

    public Task AddAsync(DateOnly day, string audience, SupportFigureChange change, CancellationToken ct)
    {
        Added.Add((day, audience, change));
        return Task.CompletedTask;
    }
}
