namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// A plan as a studio owner sees it on GET /api/v1/billing/plans (W7, 2 Dec 2026). A separate type from the
/// admin's <see cref="PlanResponse"/>, not the same type with fields set to null (the #371 precedent): what is
/// not on this record can never reach an owner. Left out on purpose:
/// - SubscriberCount: the platform-wide number of studios on the plan, which is about other tenants;
/// - each price's StripePriceId: a payment-provider identifier the owner has no use for
///   (<see cref="OwnerPlanPriceResponse.IsPurchasable"/> answers the only question it was read for).
/// Retired plans (no active price) are never listed.
/// </summary>
public record OwnerPlanResponse(
    Guid Id,
    string Name,
    int YearlyDiscountPercent,
    bool AllowBrandingRemoval,
    int? MaxArtists,
    int? MaxAppointmentsPerMonth,
    int? MaxNotificationsPerMonth,
    int? MaxStorageGb,
    int? MaxLocations,
    bool AllowApiAccess,
    bool PrioritySupport,
    bool AllowMarketingCampaigns,
    List<OwnerPlanPriceResponse> Prices,
    // As on PlanResponse: computed from the active Monthly/Yearly prices (D7), null when there is no saving.
    decimal? YearlySavingAmount,
    decimal? YearlyMonthsFree,
    // As on PlanResponse: MrrRules.PlatformCurrency, uppercased.
    string Currency,
    // W1 S2: in Pok mode, the POK prices in the studio's own currency (founding plans never listed); empty when
    // not provisioned or the currency doesn't qualify. Null in Stripe mode.
    List<OwnerPokPriceResponse>? PokPrices = null,
    // W3 (D7): SMS per calendar month; null = unlimited, 0 = none.
    int? MaxSmsPerMonth = null,
    // W1 S5a: in Pok mode, the launch offer in the studio's own currency, null unless checkout charges it (the offer is
    // open and this tier has an active offer plan in that currency). PokPrices stay the standard prices.
    OwnerPokOfferResponse? PokOffer = null,
    // CMP1: campaign emails per calendar month; null = unlimited, 0 = none.
    int? MaxCampaignEmailsPerMonth = null);

/// <summary>
/// W1 S5a: the launch offer on a plan, as the subscribe page shows it. <see cref="Prices"/> lists exactly the intervals
/// with an active offer plan; the amounts are those plans' own prices (what checkout charges), never computed from
/// <see cref="PercentOff"/>. <see cref="EndsAtUtc"/> is the instant the offer closes.
/// </summary>
public record OwnerPokOfferResponse(int PercentOff, DateTime EndsAtUtc, List<OwnerPokPriceResponse> Prices);

/// <summary>
/// A plan price as an owner sees it: no StripePriceId. <see cref="IsPurchasable"/> is true when the price is
/// active and either free or linked to a Stripe price, so the subscribe page can offer it.
/// </summary>
public record OwnerPlanPriceResponse(
    Guid Id,
    string Interval,
    decimal Price,
    bool IsActive,
    bool IsPurchasable);
