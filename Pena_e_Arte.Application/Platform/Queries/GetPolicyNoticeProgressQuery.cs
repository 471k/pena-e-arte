using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>How far the notice before a legal text changes is (PRIVACY-NOTICE), for the platform admin: counts, no person.</summary>
public record GetPolicyNoticeProgressQuery : IRequest<PolicyNoticeProgressResponse>;

/// <summary>The query has no input.</summary>
public class GetPolicyNoticeProgressValidator : AbstractValidator<GetPolicyNoticeProgressQuery>
{
}

public enum PolicyNoticeState
{
    /// <summary>No date, or the emails are switched off and none went out.</summary>
    Off,

    /// <summary>The date is too close to tell everyone seven days ahead, so the job sends nothing.</summary>
    TooLate,

    Sending,
    AllSent,

    /// <summary>The last day for emails is over and somebody didn't get theirs.</summary>
    Incomplete,
}

public class GetPolicyNoticeProgressHandler(
    IAppDbContext db, IIdentityService identity, IPolicyNoticeSettings settings, TimeProvider clock)
    : IRequestHandler<GetPolicyNoticeProgressQuery, PolicyNoticeProgressResponse>
{
    public async Task<PolicyNoticeProgressResponse> Handle(GetPolicyNoticeProgressQuery query, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        PolicyNoticeSchedule? schedule = settings.EffectiveDate is { } date ? new PolicyNoticeSchedule(date) : null;

        HashSet<Guid> open = [.. await identity.GetOpenAccountIdsAsync(ct)];
        // PolicyNoticeReceipt carries no tenant filter (it belongs to a person): this AdminOnly count needs no IgnoreQueryFilters.
        List<Row> rows = await db.PolicyNoticeReceipts.AsNoTracking()
            .Where(r => r.NoticeKey == PolicyNotices.Key)
            .Select(r => new Row(r.UserId, r.EmailState, r.EmailSentAt, r.DismissedAt != null))
            .ToListAsync(ct);

        // An account that was closed since then no longer waits for an email.
        List<Row> ofOpen = rows.Where(r => open.Contains(r.UserId)).ToList();
        int sent = rows.Count(r => r.State == PolicyNoticeEmailState.Sent);
        int failed = ofOpen.Count(r => r.State == PolicyNoticeEmailState.Failed);
        int waiting = ofOpen.Count(r => r.State is PolicyNoticeEmailState.Pending or PolicyNoticeEmailState.Sending);
        // The job writes new accounts down every ten minutes. After the last day for emails it doesn't: they need none.
        if (schedule is not null && now < schedule.EmailDeadlineUtc)
            waiting += open.Count - ofOpen.Count;

        DateOnly today = DateOnly.FromDateTime(now);
        PolicyNoticeState state = StateOf(schedule, now, open.Count, sent, waiting + failed,
            EarliestDate(open.Count, today));

        return new PolicyNoticeProgressResponse(
            PolicyNotices.Key,
            schedule?.EffectiveDate,
            schedule?.EmailDeadlineUtc,
            settings.EmailsEnabled,
            open.Count,
            sent,
            waiting,
            failed,
            rows.Count(r => r.State == PolicyNoticeEmailState.NotNeeded),
            rows.Count(r => r.Dismissed),
            rows.Min(r => r.SentAt),
            rows.Max(r => r.SentAt),
            settings.MaxEmailsPerDay,
            EarliestDate(open.Count, today.AddDays(1)),
            state.ToString());
    }

    private DateOnly EarliestDate(int people, DateOnly firstSendDay) =>
        PolicyNoticeSchedule.EarliestEffectiveDate(people, settings.MaxEmailsPerDay, firstSendDay);

    private PolicyNoticeState StateOf(
        PolicyNoticeSchedule? schedule, DateTime now, int people, int sent, int unsent, DateOnly earliestFromToday)
    {
        if (schedule is null || (!settings.EmailsEnabled && sent == 0))
            return PolicyNoticeState.Off;

        bool deadlinePassed = now >= schedule.EmailDeadlineUtc;
        // The same question the job asks before its first email.
        if (sent == 0 && people > 0 && (deadlinePassed || earliestFromToday > schedule.EffectiveDate))
            return PolicyNoticeState.TooLate;
        if (unsent == 0)
            return PolicyNoticeState.AllSent;
        return deadlinePassed ? PolicyNoticeState.Incomplete : PolicyNoticeState.Sending;
    }

    private sealed record Row(Guid UserId, PolicyNoticeEmailState State, DateTime? SentAt, bool Dismissed);
}
