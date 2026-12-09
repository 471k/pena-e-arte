using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Commands;

/// <summary>
/// R6 — snapshots BilledUnitAmount on every pre-Batch-2b subscription so MrrRules stops
/// falling back to the live PlanPrice list for them. Idempotent: only rows still null are
/// touched, so it is safe to re-run. Every such row is snapshotted from its plan's Monthly
/// price, and listed back for the admin to review since nothing is billed by this action.
/// W9 (9 Dec 2026): the half that read a card-billed subscription's price from Stripe is gone;
/// a row that still carries a Stripe subscription id (never in production) is snapshotted like
/// the rest.
/// </summary>
public record BackfillSubscriptionBilledAmountsCommand
    : IRequest<BackfillSubscriptionBilledAmountsResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.SubscriptionBilledAmountsBackfilled;
    public string AuditTargetType => AuditTargetTypes.Platform;
    public Guid AuditTargetId => Guid.Empty; // platform-wide, no single target

    // Set by the handler before it returns — AuditLogBehavior builds the audit metadata AFTER
    // next(ct) completes, reading these back off the same command instance (same pattern as
    // CancelSubscriptionCommand). Counts only, never studio ids.
    public int? CashBilledSnapshotted { get; set; }
}

public class BackfillSubscriptionBilledAmountsHandler(
    IAppDbContext db,
    ILogger<BackfillSubscriptionBilledAmountsHandler> logger)
    : IRequestHandler<BackfillSubscriptionBilledAmountsCommand, BackfillSubscriptionBilledAmountsResponse>
{
    public async Task<BackfillSubscriptionBilledAmountsResponse> Handle(
        BackfillSubscriptionBilledAmountsCommand command, CancellationToken ct)
    {
        List<Subscription> cashBilled = await db.Subscriptions
            .Include(s => s.Plan)
                .ThenInclude(p => p!.Prices)
            .Where(s => s.BilledUnitAmount == null)
            .ToListAsync(ct);

        // IgnoreQueryFilters approved: usage #5 — the admin-only backfill is cross-tenant, and the
        // review list needs each studio's name + slug (not a bare id) to be readable.
        List<Guid> cashStudioIds = cashBilled.Select(s => s.StudioId).ToList();
        Dictionary<Guid, (string Name, string Slug)> studioLabels = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => cashStudioIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => (s.Name, s.Slug), ct);

        List<CashBilledSnapshotResponse> cashBilledSnapshots = [];
        foreach (Subscription sub in cashBilled)
        {
            decimal monthlyPrice = sub.Plan?.Prices
                .FirstOrDefault(pp => pp.Interval == Domain.Enums.BillingInterval.Monthly)?.Price ?? 0m;

            sub.BilledUnitAmount = monthlyPrice;
            sub.BilledQuantity = 1;
            sub.BilledCurrency = MrrRules.PlatformCurrency;
            (string Name, string Slug) label = studioLabels.GetValueOrDefault(sub.StudioId);
            cashBilledSnapshots.Add(new CashBilledSnapshotResponse(
                sub.StudioId, label.Name ?? string.Empty, label.Slug ?? string.Empty, monthlyPrice));
        }

        await db.SaveChangesAsync(ct);

        command.CashBilledSnapshotted = cashBilledSnapshots.Count;

        logger.LogInformation(
            "Billed-amount backfill: {CashBilledCount} subscription(s) snapshotted from the plan's monthly price",
            cashBilledSnapshots.Count);

        // The two card-billed counts are always 0 since W9; the response keeps them for an admin tab on an older bundle.
        return new BackfillSubscriptionBilledAmountsResponse(0, 0, cashBilledSnapshots);
    }
}

// Required by the "no endpoint without a validator" rule, even with no properties.
public class BackfillSubscriptionBilledAmountsValidator : AbstractValidator<BackfillSubscriptionBilledAmountsCommand>
{
    // No properties to validate — validator satisfies the registration convention.
}
