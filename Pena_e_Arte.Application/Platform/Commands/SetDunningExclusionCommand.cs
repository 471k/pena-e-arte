using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Commands;

public record SetDunningExclusionCommand(Guid StudioId, SetDunningExclusionRequest Request) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionDunningExclusionChanged;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;
}

/// <summary>
/// "Exclude From Dunning". On a card plan it stops the reminder emails about a failed payment. On a plan paid in cash or by
/// bank transfer it stops the emails about an unpaid month and the move to Free as well (CASH-PLANS, Phi, 23 Dec 2026).
/// <para>Turning it off again starts such a month over: the notes of what was sent are emptied, so the owner gets the
/// first email and seven full days, also when the day they were told about has passed meanwhile.</para>
/// </summary>
public class SetDunningExclusionHandler(IAppDbContext db)
    : IRequestHandler<SetDunningExclusionCommand>
{
    public async Task Handle(SetDunningExclusionCommand command, CancellationToken ct)
    {
        // Under the row lock, like every other change to a subscription: the hourly sweep may be moving this one.
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(command.StudioId, ct);

        // IgnoreQueryFilters approved: usage #5 — cross-tenant subscription admin action,
        // AdminOnly. See architecture.md and ExtendTrialCommand's identical precedent.
        Domain.Entities.Subscription subscription = await db.Subscriptions
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.StudioId == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), command.StudioId);

        if (subscription.DunningExcludedManually && !command.Request.Excluded)
        {
            subscription.CashNoticeFor = null;
            subscription.CashNoticeAt = null;
            subscription.CashReminderFor = null;
        }

        subscription.DunningExcludedManually = command.Request.Excluded;

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
    }
}
