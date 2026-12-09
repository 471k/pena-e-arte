using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// GET /api/v1/billing/subscription/pok-change/quote?planId=&amp;billingInterval= (OwnerOnly, W1 S4c): what changing the
/// studio's POK card plan to this plan and interval does (<see cref="PokPlanChanges.BuildAsync"/>). The change command
/// rebuilds it and compares, so the figures shown are the figures applied (O07). S4-auto: <c>SavedCardCharge</c> says
/// whether confirming charges the saved card: at once for an upgrade (<see cref="PokSavedCardUpgrade.Applies"/>), at
/// the period end for a downgrade (<see cref="PokPeriodEndCharger.Applies"/>); false while
/// <see cref="ISavedCardPlanChange"/> is off.
/// </summary>
public record GetPokPlanChangeQuoteQuery(Guid PlanId, string BillingInterval) : IRequest<PokPlanChangeQuoteResponse>;

public class GetPokPlanChangeQuoteValidator : AbstractValidator<GetPokPlanChangeQuoteQuery>
{
    public GetPokPlanChangeQuoteValidator()
    {
        RuleFor(q => q.PlanId).NotEmpty();
        RuleFor(q => q.BillingInterval)
            .Must(PokPlanChangeTarget.IsInterval).WithMessage("Billing interval must be Monthly or Yearly.");
    }
}

public class GetPokPlanChangeQuoteHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IBillingProviderSettings settings,
    ILaunchOffer launchOffer,
    TimeProvider clock,
    ISavedCardPlanChange savedCard)
    : IRequestHandler<GetPokPlanChangeQuoteQuery, PokPlanChangeQuoteResponse>
{
    public async Task<PokPlanChangeQuoteResponse> Handle(GetPokPlanChangeQuoteQuery query, CancellationToken ct)
    {
        PokPlanChangeTarget target = await PokPlanChangeTarget.LoadAsync(db, settings, tenant.StudioId, ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        PokPlanChangeQuote quote = await PokPlanChanges.BuildAsync(
            db, target.Billed.Subscription, target.Merchant, target.Currency, query.PlanId,
            Enum.Parse<BillingInterval>(query.BillingInterval, ignoreCase: true), launchOffer.IsOpen(now), now, ct);
        bool onSavedCard = quote.Kind == PokPlanChangeKind.Downgrade
            ? PokPeriodEndCharger.Applies(savedCard.Enabled, target.Billed.Merchant, quote.PlanRow)
            : PokSavedCardUpgrade.Applies(savedCard.Enabled, quote.Kind, target);
        return onSavedCard ? quote.Response with { SavedCardCharge = true } : quote.Response;
    }
}

/// <summary>W1 S4c: the studio's POK card plan, checked for a change: POK mode, billed on POK, active (not past due), not
/// already ending, and a currency POK sells. The merchant is the active one (new subscriptions are created there).</summary>
public sealed record PokPlanChangeTarget(PokBilledSubscription Billed, string Merchant, string Currency)
{
    public static bool IsInterval(string? value) =>
        string.Equals(value, nameof(BillingInterval.Monthly), StringComparison.OrdinalIgnoreCase)
        || string.Equals(value, nameof(BillingInterval.Yearly), StringComparison.OrdinalIgnoreCase);

    public static async Task<PokPlanChangeTarget> LoadAsync(
        IAppDbContext db, IBillingProviderSettings settings, Guid studioId, CancellationToken ct)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new NotFoundException("POK plan change", "disabled");
        string merchant = settings.ActiveMerchantId
            ?? throw new BusinessRuleViolationException("Card payment isn't available right now. Please try again later.");

        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(db, studioId, ct);
        if (!billed.BilledOnPok)
            throw new BusinessRuleViolationException(PokPlanChanges.NotOnPok);
        if (billed.Subscription.Status != SubscriptionStatus.Active)
            throw new BusinessRuleViolationException(PokPlanChanges.NeedsActivePlan);
        if (billed.Subscription.CancelAtPeriodEnd)
            throw new ConflictException(PokPlanChanges.AlreadyEnding(billed.Subscription.CurrentPeriodEnd));

        string? studioCurrency = await db.Studios.AsNoTracking()
            .Where(s => s.Id == studioId).Select(s => s.Currency).FirstOrDefaultAsync(ct);
        string currency = PokCurrencies.ForStudio(studioCurrency)
            ?? throw new BusinessRuleViolationException(
                "Set your studio's currency to ALL or EUR in Studio settings before paying by card.");
        return new PokPlanChangeTarget(billed, merchant, currency);
    }
}
