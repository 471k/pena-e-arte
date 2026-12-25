using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.SupportAssistant.Queries;

/// <summary>How support is doing, for the admin (SUPPORT-ASSISTANT 17.2).</summary>
/// <param name="Days">7, 30 or 90 UTC days, today included.</param>
public record GetSupportFiguresQuery(int Days) : IRequest<SupportFiguresResponse>
{
    public static readonly int[] Periods = [7, 30, 90];
}

public class GetSupportFiguresValidator : AbstractValidator<GetSupportFiguresQuery>
{
    public GetSupportFiguresValidator() =>
        RuleFor(q => q.Days).Must(d => GetSupportFiguresQuery.Periods.Contains(d)).WithMessage("Days must be 7, 30 or 90.");
}

public class GetSupportFiguresHandler(
    IAppDbContext db, ISupportFigures figures, ISupportSettings settings, SupportAvailability availability, TimeProvider clock)
    : IRequestHandler<GetSupportFiguresQuery, SupportFiguresResponse>
{
    public const int MostUnanswered = 20;

    /// <summary>The newest ones that are looked at. A chat lives seven days, so this is far above a week's worth.</summary>
    private const int UnansweredRead = 2000;

    public async Task<SupportFiguresResponse> Handle(GetSupportFiguresQuery query, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateOnly today = DateOnly.FromDateTime(now);
        DateOnly first = today.AddDays(1 - query.Days);
        DateTime from = first.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        List<SupportDailyStat> stats = await db.SupportDailyStats.AsNoTracking()
            .Where(s => s.Date >= first && s.Date <= today)
            .ToListAsync(ct);
        Dictionary<DateOnly, int> chats = stats.GroupBy(s => s.Date).ToDictionary(g => g.Key, g => g.Sum(s => s.Conversations));

        IQueryable<FeedbackReport> requests = db.FeedbackReports.Where(r => r.Type == FeedbackType.SupportRequest && r.CreatedAt >= from);
        int requestCount = await requests.CountAsync(ct);
        int chatsWithRequest = await requests.Where(r => r.SupportConversationId != null)
            .Select(r => r.SupportConversationId).Distinct().CountAsync(ct);
        int allChats = stats.Sum(s => s.Conversations);

        return new SupportFiguresResponse(
            query.Days,
            Enumerable.Range(0, query.Days).Select(first.AddDays).Select(d => new SupportFiguresDay(d, chats.GetValueOrDefault(d))).ToList(),
            allChats,
            // A request can come from a chat that began the day before the period.
            Math.Min(chatsWithRequest, allChats),
            stats.Sum(s => s.Answered),
            stats.Sum(s => s.NoAnswer),
            stats.Sum(s => s.Helpful),
            stats.Sum(s => s.NotHelpful),
            requestCount,
            stats.Sum(s => s.ModelCalls),
            stats.Sum(s => s.FailedCalls),
            await figures.MonthCostAsync(today, ct),
            settings.CostAlertUsd,
            settings.CostCeilingUsd,
            (await availability.StateAsync(isGuest: false, ct)).ToString(),
            await UnansweredAsync(now, ct));
    }

    /// <summary>What people asked and got no answer to in the last seven days, the most frequent first. Only questions: a serious
    /// message is never among them (its outcome is another), and a call that failed says nothing about the articles.</summary>
    private async Task<List<SupportUnansweredQuestion>> UnansweredAsync(DateTime now, CancellationToken ct)
    {
        DateTime since = now - SupportConversation.KeepFor;
        List<string> texts = await (
                from answer in db.SupportMessages
                join question in db.SupportMessages
                    on new { answer.ConversationId, Number = answer.Number - 1 } equals new { question.ConversationId, question.Number }
                where answer.Outcome == SupportOutcomes.NoAnswer && answer.CreatedAt >= since && question.Sender == SupportMessage.FromPerson
                    // A failed call has a prompt version and no words of the model.
                    && (answer.PromptVersion == null || answer.OutputTokens > 0)
                orderby answer.CreatedAt descending
                select question.Text)
            .Take(UnansweredRead)
            .ToListAsync(ct);

        return texts.Select(SupportQuestionMask.Apply)
            .GroupBy(SupportText.Normalize)
            .Where(same => same.Key.Length > 0)
            // GroupBy keeps the order, so the first of a group is the one asked last.
            .Select(same => new SupportUnansweredQuestion(same.First(), same.Count()))
            .OrderByDescending(q => q.Count)
            .Take(MostUnanswered)
            .ToList();
    }
}
