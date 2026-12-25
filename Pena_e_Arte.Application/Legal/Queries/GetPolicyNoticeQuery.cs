using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Legal.Queries;

/// <summary>The notice the caller still has to see, or null: none is running, they closed it, or the change day has come
/// (PRIVACY-NOTICE, N4).</summary>
public record GetPolicyNoticeQuery : IRequest<PolicyNoticeResponse?>;

/// <summary>The query has no input; the caller comes from the token.</summary>
public class GetPolicyNoticeValidator : AbstractValidator<GetPolicyNoticeQuery>
{
}

public class GetPolicyNoticeHandler(
    IAppDbContext db, ICurrentUser currentUser, IPolicyNoticeSettings settings, TimeProvider clock)
    : IRequestHandler<GetPolicyNoticeQuery, PolicyNoticeResponse?>
{
    public async Task<PolicyNoticeResponse?> Handle(GetPolicyNoticeQuery query, CancellationToken ct)
    {
        if (settings.EffectiveDate is not { } effectiveDate
            || clock.GetUtcNow().UtcDateTime >= new PolicyNoticeSchedule(effectiveDate).EffectiveAtUtc)
            return null;

        bool closed = await db.PolicyNoticeReceipts.AnyAsync(
            r => r.NoticeKey == PolicyNotices.Key && r.UserId == currentUser.UserId && r.DismissedAt != null, ct);
        return closed ? null : new PolicyNoticeResponse(PolicyNotices.Key, effectiveDate, PolicyNotices.InApp(effectiveDate));
    }
}
