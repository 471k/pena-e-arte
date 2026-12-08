using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Plans.Commands;

// Plan is admin-owned, not tenant-scoped — this is a genuinely platform-wide action
// with no single studio target, so AuditStudioId is left at its default (null).
public record UpdatePlanCommand(Guid PlanId, UpdatePlanRequest Request) : IRequest<PlanResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.PlanUpdated;
    public string AuditTargetType => AuditTargetTypes.Plan;
    public Guid AuditTargetId => PlanId;
}

public class UpdatePlanHandler(
    IAppDbContext db,
    IStripeBillingService stripe,
    ILogger<UpdatePlanHandler> logger)
    : IRequestHandler<UpdatePlanCommand, PlanResponse>
{
    public async Task<PlanResponse> Handle(UpdatePlanCommand command, CancellationToken ct)
    {
        Plan plan = await db.Plans
            .Include(p => p.Prices)
            .FirstOrDefaultAsync(p => p.Id == command.PlanId, ct)
            ?? throw new NotFoundException(nameof(Plan), command.PlanId);

        UpdatePlanRequest req = command.Request;

        plan.Name = req.Name;
        plan.YearlyDiscountPercent = req.YearlyDiscountPercent;
        plan.AllowBrandingRemoval = req.AllowBrandingRemoval;
        plan.MaxArtists = req.MaxArtists;
        plan.MaxAppointmentsPerMonth = req.MaxAppointmentsPerMonth;
        plan.MaxNotificationsPerMonth = req.MaxNotificationsPerMonth;
        plan.MaxStorageGb = req.MaxStorageGb;
        plan.MaxLocations = req.MaxLocations;
        plan.MaxSmsPerMonth = req.MaxSmsPerMonth;
        plan.MaxCampaignEmailsPerMonth = req.MaxCampaignEmailsPerMonth;
        plan.AllowApiAccess = req.AllowApiAccess;
        plan.PrioritySupport = req.PrioritySupport;
        plan.AllowMarketingCampaigns = req.AllowMarketingCampaigns;

        List<PlanPrice> existingPrices = plan.Prices.ToList();
        List<BillingInterval> requestedIntervals = req.Prices
            .Select(pr => Enum.Parse<BillingInterval>(pr.Interval, ignoreCase: true))
            .ToList();

        foreach (PlanPriceRequest pr in req.Prices)
        {
            BillingInterval interval = Enum.Parse<BillingInterval>(pr.Interval, ignoreCase: true);
            PlanPrice? existing = existingPrices.FirstOrDefault(pp => pp.Interval == interval);
            if (existing is not null)
            {
                // G2 — a price change is only blocked while a subscriber on it has not yet been
                // billed-amount-snapshotted: changing PlanPrice never touches Stripe, so once
                // every affected subscription carries its own BilledUnitAmount snapshot, an
                // existing subscriber keeps billing at their original Stripe price regardless
                // of what this row says afterward — only new sales read the changed row.
                bool changesRevenue = existing.Price != pr.Price || existing.StripePriceId != pr.StripePriceId;
                if (changesRevenue)
                {
                    bool anyUnsnapshotted = await db.Subscriptions.AnyAsync(s =>
                        ((s.PlanId == plan.Id && s.BillingInterval == interval)
                         || (s.PendingPlanId == plan.Id && s.PendingBillingInterval == interval))
                        && s.BilledUnitAmount == null, ct);
                    if (anyUnsnapshotted)
                        throw new BusinessRuleViolationException(
                            $"{await CountSubscribersAsync(db, plan.Id, interval, ct)} subscribed studio(s) on this "
                            + "price have not been billing-amount-snapshotted yet. Run the backfill "
                            + "(POST /platform/subscriptions/backfill-billed-amounts) before changing it.");
                }

                // G3 — a newly-set/changed StripePriceId, or a Price edit on an already-linked
                // row (still allowed here when subscriberCount == 0), must match Stripe's
                // amount/interval — otherwise a zero-subscriber row could drift out of sync
                // with Stripe and only surface as a wrong MRR once someone actually subscribes.
                bool stripeLinkChanged = existing.StripePriceId != pr.StripePriceId;
                bool linkedPriceEdited = existing.StripePriceId == pr.StripePriceId && existing.Price != pr.Price;
                if (pr.StripePriceId is not null && (stripeLinkChanged || linkedPriceEdited))
                    await CreatePlanHandler.ValidateStripePriceAsync(stripe, pr.StripePriceId, pr.Price, interval, ct);

                existing.Price = pr.Price;
                existing.StripePriceId = pr.StripePriceId;
                existing.IsActive = pr.IsActive;
            }
            else
            {
                if (pr.StripePriceId is not null)
                    await CreatePlanHandler.ValidateStripePriceAsync(stripe, pr.StripePriceId, pr.Price, interval, ct);

                db.PlanPrices.Add(new PlanPrice
                {
                    PlanId = plan.Id,
                    Interval = interval,
                    Price = pr.Price,
                    StripePriceId = pr.StripePriceId,
                    IsActive = pr.IsActive,
                });
            }
        }

        // G1 — a price interval present on the existing plan but NOT in the request would
        // normally be removed entirely (an admin turning an interval off from the editor).
        // If a studio is on it (or scheduled onto it), it is deactivated instead — removing
        // the row would silently change reported revenue without anything changing in Stripe.
        foreach (PlanPrice stale in existingPrices.Where(ep => !requestedIntervals.Contains(ep.Interval)))
        {
            int subscriberCount = await CountSubscribersAsync(db, plan.Id, stale.Interval, ct);
            if (subscriberCount > 0)
            {
                stale.IsActive = false;
                logger.LogWarning(
                    "Plan {PlanId} price interval {Interval} was dropped from the editor but has "
                    + "{SubscriberCount} subscriber(s) — deactivated instead of removed",
                    plan.Id, stale.Interval, subscriberCount);
            }
            else
            {
                db.PlanPrices.Remove(stale);
            }
        }

        await db.SaveChangesAsync(ct);

        int totalSubscriberCount = await db.Subscriptions
            .CountAsync(s => s.PlanId == plan.Id, ct);

        return CreatePlanHandler.Map(plan, totalSubscriberCount);
    }

    private static Task<int> CountSubscribersAsync(
        IAppDbContext db, Guid planId, BillingInterval interval, CancellationToken ct) =>
        db.Subscriptions.CountAsync(s =>
            (s.PlanId == planId && s.BillingInterval == interval)
            || (s.PendingPlanId == planId && s.PendingBillingInterval == interval), ct);
}

public class UpdatePlanValidator : AbstractValidator<UpdatePlanCommand>
{
    public UpdatePlanValidator()
    {
        RuleFor(x => x.PlanId).NotEmpty();
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.YearlyDiscountPercent).InclusiveBetween(0, 100);
        RuleFor(x => x.Request.Prices).NotEmpty()
            .WithMessage("At least one billing interval must be provided.");
        RuleForEach(x => x.Request.Prices).ChildRules(price =>
        {
            price.RuleFor(p => p.Interval)
                .NotEmpty()
                .Must(v => Enum.TryParse<BillingInterval>(v, ignoreCase: true, out _))
                .WithMessage("Interval must be 'Monthly' or 'Yearly'.");
            price.RuleFor(p => p.Price).GreaterThanOrEqualTo(0);
        });
        RuleFor(x => x.Request.Prices)
            .Must(prices => prices
                .Select(p => p.Interval.ToUpperInvariant())
                .Distinct().Count() == prices.Count)
            .WithMessage("Each billing interval may only appear once.");
        // See CreatePlanValidator — a plan is either fully free or fully paid, never mixed.
        RuleFor(x => x.Request.Prices)
            .Must(prices => prices.Count == 0
                || prices.All(p => p.Price == 0) || prices.All(p => p.Price > 0))
            .WithMessage("A plan must be either fully free (all prices = 0) or fully paid (all prices > 0).");
        RuleFor(x => x.Request.MaxArtists).GreaterThan(0)
            .When(x => x.Request.MaxArtists is not null);
        RuleFor(x => x.Request.MaxAppointmentsPerMonth).GreaterThan(0)
            .When(x => x.Request.MaxAppointmentsPerMonth is not null);
        RuleFor(x => x.Request.MaxNotificationsPerMonth).GreaterThan(0)
            .When(x => x.Request.MaxNotificationsPerMonth is not null);
        RuleFor(x => x.Request.MaxStorageGb).GreaterThan(0)
            .When(x => x.Request.MaxStorageGb is not null);
        RuleFor(x => x.Request.MaxLocations).GreaterThan(0)
            .When(x => x.Request.MaxLocations is not null);
        // 0 is valid: Free sends no SMS (W3).
        RuleFor(x => x.Request.MaxSmsPerMonth).GreaterThanOrEqualTo(0)
            .When(x => x.Request.MaxSmsPerMonth is not null);
        // 0 is valid: a plan without campaigns sends none (CMP1).
        RuleFor(x => x.Request.MaxCampaignEmailsPerMonth).GreaterThanOrEqualTo(0)
            .When(x => x.Request.MaxCampaignEmailsPerMonth is not null);
    }
}
