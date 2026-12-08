using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Commands;

/// <summary>
/// W1 S4b: an admin records that a refund owed by bank transfer was paid (POST /platform/refunds/{id}/mark-paid,
/// AdminOnly). Stores when, who and the transfer's own reference; never an account number (the validator refuses
/// anything shaped like an IBAN, §0.3 item 1: no bank details in the app). A refund already marked paid can't be marked
/// again (409): the first record stands.
/// </summary>
public record MarkRefundPaidCommand(Guid RefundId, string Reference) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionRefundMarkedPaid;
    public string AuditTargetType => AuditTargetTypes.Subscription;
    public Guid AuditTargetId => AuditedStudioId;
    public Guid? AuditStudioId => AuditedStudioId;

    // Set by the handler (AuditLogBehavior reads them after it runs): the studio, amount and currency only.
    public Guid AuditedStudioId { get; set; }
    public decimal? PaidAmount { get; set; }
    public string? PaidCurrency { get; set; }
}

public class MarkRefundPaidValidator : AbstractValidator<MarkRefundPaidCommand>
{
    public const string NotAnAccountNumber = "Enter the transfer's reference, not an account number";

    private static readonly Regex IbanShape = new(@"^[A-Z]{2}\d{2}[A-Z0-9]{10,30}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    public MarkRefundPaidValidator()
    {
        RuleFor(x => x.RefundId).NotEmpty();
        RuleFor(x => x.Reference)
            .Must(r => !string.IsNullOrWhiteSpace(r)).WithMessage("Enter the transfer's reference.")
            .MaximumLength(64).WithMessage("The reference can be at most 64 characters.");
        RuleFor(x => x.Reference).Must(r => !LooksLikeIban(r)).WithMessage(NotAnAccountNumber)
            .When(x => !string.IsNullOrWhiteSpace(x.Reference));
    }

    /// <summary>Spaces removed, upper case: "AL47 2121 1009 ..." and "al47212110090000000235698741" both match.</summary>
    public static bool LooksLikeIban(string? text) =>
        text is not null && IbanShape.IsMatch(Regex.Replace(text, @"\s+", string.Empty, RegexOptions.None, TimeSpan.FromMilliseconds(100)).ToUpperInvariant());
}

public class MarkRefundPaidHandler(IAppDbContext db, ICurrentUser currentUser, TimeProvider clock, ILogger<MarkRefundPaidHandler> logger)
    : IRequestHandler<MarkRefundPaidCommand>
{
    public async Task Handle(MarkRefundPaidCommand command, CancellationToken ct)
    {
        // SubscriptionRefund is not a TenantEntity (no query filter); AdminOnly endpoint.
        SubscriptionRefund refund = await db.SubscriptionRefunds.FirstOrDefaultAsync(r => r.Id == command.RefundId, ct)
            ?? throw new NotFoundException(nameof(SubscriptionRefund), command.RefundId);

        if (refund.Method != RefundMethod.BankTransfer)
            throw new BusinessRuleViolationException("Only a refund owed by bank transfer can be marked as paid here.");
        if (refund.PaidAt is { } paidAt)
            throw new ConflictException($"This refund was already marked as paid on {paidAt:d MMM yyyy} (UTC).");
        if (refund.Status != RefundStatus.Pending || refund.Amount <= 0m)
            throw new BusinessRuleViolationException("There is nothing owed on this refund.");

        DateTime now = clock.GetUtcNow().UtcDateTime;
        refund.Status = RefundStatus.Succeeded;
        refund.PaidAt = now;
        refund.PaidByUserId = currentUser.UserId;
        refund.TransferReference = command.Reference.Trim();
        refund.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        command.AuditedStudioId = refund.StudioId;
        command.PaidAmount = refund.Amount;
        command.PaidCurrency = refund.Currency;
        logger.LogInformation("Refund for studio {StudioId} marked paid by bank transfer: {Amount} {Currency}",
            refund.StudioId, refund.Amount, refund.Currency);
    }
}
