using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary><see cref="ISupportFigures"/> on <c>support_daily_stats</c>.</summary>
public sealed class SupportFigures(AppDbContext db) : ISupportFigures
{
    public async Task<decimal> MonthCostAsync(DateOnly day, CancellationToken ct)
    {
        DateOnly first = new(day.Year, day.Month, 1);
        DateOnly next = first.AddMonths(1);
        return await db.SupportDailyStats.Where(s => s.Date >= first && s.Date < next).SumAsync(s => s.CostUsd, ct);
    }

    public Task AddAsync(DateOnly day, string audience, SupportFigureChange c, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO `support_daily_stats`
                 (`Date`, `Audience`, `Conversations`, `Answered`, `NoAnswer`, `Escalated`, `QuotaBlocked`, `FixedReplies`, `Helpful`,
                  `NotHelpful`, `ModelCalls`, `FailedCalls`, `InputTokens`, `OutputTokens`, `CacheReadTokens`, `CacheWriteTokens`, `CostUsd`)
             VALUES
                 ({day}, {audience}, {c.Conversations}, {c.Answered}, {c.NoAnswer}, {c.Escalated}, {c.QuotaBlocked}, {c.FixedReplies}, {c.Helpful},
                  {c.NotHelpful}, {c.ModelCalls}, {c.FailedCalls}, {c.Tokens.Input}, {c.Tokens.Output}, {c.Tokens.CacheRead}, {c.Tokens.CacheWrite}, {c.CostUsd})
             AS n
             ON DUPLICATE KEY UPDATE
                 `Conversations` = `support_daily_stats`.`Conversations` + n.`Conversations`,
                 `Answered` = `support_daily_stats`.`Answered` + n.`Answered`,
                 `NoAnswer` = `support_daily_stats`.`NoAnswer` + n.`NoAnswer`,
                 `Escalated` = `support_daily_stats`.`Escalated` + n.`Escalated`,
                 `QuotaBlocked` = `support_daily_stats`.`QuotaBlocked` + n.`QuotaBlocked`,
                 `FixedReplies` = `support_daily_stats`.`FixedReplies` + n.`FixedReplies`,
                 `Helpful` = `support_daily_stats`.`Helpful` + n.`Helpful`,
                 `NotHelpful` = `support_daily_stats`.`NotHelpful` + n.`NotHelpful`,
                 `ModelCalls` = `support_daily_stats`.`ModelCalls` + n.`ModelCalls`,
                 `FailedCalls` = `support_daily_stats`.`FailedCalls` + n.`FailedCalls`,
                 `InputTokens` = `support_daily_stats`.`InputTokens` + n.`InputTokens`,
                 `OutputTokens` = `support_daily_stats`.`OutputTokens` + n.`OutputTokens`,
                 `CacheReadTokens` = `support_daily_stats`.`CacheReadTokens` + n.`CacheReadTokens`,
                 `CacheWriteTokens` = `support_daily_stats`.`CacheWriteTokens` + n.`CacheWriteTokens`,
                 `CostUsd` = `support_daily_stats`.`CostUsd` + n.`CostUsd`
             """, ct);
}
