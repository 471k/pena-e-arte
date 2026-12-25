using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Legal.Commands;

/// <summary>The caller closed the notice in the app: it stays closed on all their devices (PRIVACY-NOTICE, N4).</summary>
public record DismissPolicyNoticeCommand(string Key) : IRequest;

public class DismissPolicyNoticeValidator : AbstractValidator<DismissPolicyNoticeCommand>
{
    public DismissPolicyNoticeValidator()
    {
        RuleFor(x => x.Key).Equal(PolicyNotices.Key).WithMessage("There is no such notice.");
    }
}

public class DismissPolicyNoticeHandler(
    IAppDbContext db, ICurrentUser currentUser, IPolicyNoticeSettings settings, TimeProvider clock)
    : IRequestHandler<DismissPolicyNoticeCommand>
{
    public async Task Handle(DismissPolicyNoticeCommand command, CancellationToken ct)
    {
        // Switched off: there is nothing to close, and nothing is written.
        if (settings.EffectiveDate is not { } effectiveDate)
            return;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (await DismissOwnRowAsync(now, ct))
            return;

        // No row yet. Before the last day for emails the person still gets theirs, closing the notice doesn't replace it.
        bool needsEmail = now < new PolicyNoticeSchedule(effectiveDate).EmailDeadlineUtc;
        PolicyNoticeReceipt receipt = PolicyNoticeReceipt.Create(PolicyNotices.Key, currentUser.UserId, needsEmail, now);
        receipt.Dismiss(now);
        db.PolicyNoticeReceipts.Add(receipt);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another tab, or the job that writes a row for everyone, was faster (unique index): close that row.
            db.PolicyNoticeReceipts.Entry(receipt).State = EntityState.Detached;
            if (!await DismissOwnRowAsync(now, ct))
                throw;
        }
    }

    private async Task<bool> DismissOwnRowAsync(DateTime now, CancellationToken ct)
    {
        PolicyNoticeReceipt? receipt = await db.PolicyNoticeReceipts
            .FirstOrDefaultAsync(r => r.NoticeKey == PolicyNotices.Key && r.UserId == currentUser.UserId, ct);
        if (receipt is null)
            return false;

        receipt.Dismiss(now);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
