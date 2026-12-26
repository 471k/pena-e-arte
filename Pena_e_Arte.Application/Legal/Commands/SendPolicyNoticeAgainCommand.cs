using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Legal.Commands;

/// <summary>
/// The admin gives accounts whose three tries are used up their tries back (NOTICE-SEND-AGAIN). Three tries an hour apart are
/// over after about three hours, so one bad morning at the email provider would leave people without the notice for good.
/// <para>
/// It sends nothing itself: <see cref="SendPolicyNoticeEmailsCommand"/> does, within ten minutes and inside the daily limits.
/// So a second click finds nothing to do.
/// </para>
/// </summary>
public record SendPolicyNoticeAgainCommand : IRequest<PolicyNoticeSentAgainResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.PolicyNoticeSentAgain;
    public string AuditTargetType => AuditTargetTypes.Platform;
    public Guid AuditTargetId => Guid.Empty; // platform-wide, no single target

    // Set by the handler; read back by AuditLogBehavior.
    public int Accounts { get; set; }
    public bool ShouldAudit => Accounts > 0;
}

public class SendPolicyNoticeAgainValidator : AbstractValidator<SendPolicyNoticeAgainCommand>
{
    // No input.
}

public class SendPolicyNoticeAgainHandler(
    IAppDbContext db,
    IIdentityService identity,
    IPolicyNoticeSettings settings,
    TimeProvider clock,
    ILogger<SendPolicyNoticeAgainHandler> logger)
    : IRequestHandler<SendPolicyNoticeAgainCommand, PolicyNoticeSentAgainResponse>
{
    public async Task<PolicyNoticeSentAgainResponse> Handle(SendPolicyNoticeAgainCommand command, CancellationToken ct)
    {
        if (settings.EffectiveDate is not { } effectiveDate || !settings.EmailsEnabled)
            throw new BusinessRuleViolationException("The notice isn't switched on.");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (now >= new PolicyNoticeSchedule(effectiveDate).EmailDeadlineUtc)
            throw new BusinessRuleViolationException("The last day for emails is over.");

        HashSet<Guid> open = [.. await identity.GetOpenAccountIdsAsync(ct)];
        // PolicyNoticeReceipt carries no tenant filter (it belongs to a person): this AdminOnly write needs no IgnoreQueryFilters.
        List<PolicyNoticeReceipt> usedUp = await db.PolicyNoticeReceipts
            .Where(r => r.NoticeKey == PolicyNotices.Key && r.Attempts >= PolicyNoticeReceipt.MaxAttempts)
            .ToListAsync(ct);
        int accounts = usedUp.Count(r => open.Contains(r.UserId) && r.TryAgain(now));
        await db.SaveChangesAsync(ct);

        command.Accounts = accounts;
        logger.LogInformation("Policy notice {NoticeKey}: {Accounts} accounts are tried again", PolicyNotices.Key, accounts);
        return new PolicyNoticeSentAgainResponse(accounts);
    }
}
