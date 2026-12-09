namespace Pena_e_Arte.Contracts.Responses.Public;

/// <summary>One purchasable billing cadence of a tier. Price is in the response's Currency.</summary>
public record PublicPlanPriceResponse(string Interval, decimal Price);

/// <summary>
/// W1 S5a, contracts §2: the launch offer on a tier, present only when checkout really charges it (the offer is open and
/// the tier has an active offer plan). <see cref="Prices"/> lists exactly the intervals that have one, in the response's
/// Currency; the amounts are the offer plans' own prices, never computed from <see cref="PercentOff"/>.
/// <see cref="EndsAtUtc"/> is the instant the offer closes (ISO 8601, "Z"); the page names the day before as the last day.
/// </summary>
public record PublicPlanOfferResponse(int PercentOff, DateTime EndsAtUtc, List<PublicPlanPriceResponse> Prices);

/// <summary>
/// Anonymous, marketing-page view of a subscription tier. Deliberately a separate, smaller
/// shape than the owner/admin <c>PlanResponse</c>: no plan id, no Stripe price ids, no
/// subscriber count and no <c>PrioritySupport</c> (unimplemented, hidden from every UI).
/// A null limit means unlimited.
/// </summary>
public record PublicPlanResponse(
    string Name,
    string Currency,
    List<PublicPlanPriceResponse> Prices,
    // Computed from the active Monthly/Yearly prices — never from Plan.YearlyDiscountPercent.
    // Null when either price is missing or the yearly price does not save against monthly.
    decimal? YearlyMonthsFree,
    bool AllowBrandingRemoval,
    bool AllowMarketingCampaigns,
    bool AllowApiAccess,
    int? MaxArtists,
    int? MaxAppointmentsPerMonth,
    int? MaxNotificationsPerMonth,
    int? MaxStorageGb,
    int? MaxLocations,
    // W2 phase 5 (contracts §1.8): the trial length in days on a paid plan (TrialPolicy.Days); null on Free.
    int? TrialDays,
    // LP2 (5 Dec): true when a lapsed trial moves to the Free plan, i.e. billing runs on POK (the switch that enables
    // R14 in TrialExpiryJob); false on Stripe, where it goes read-only for the grace period, then Cancelled. The same on
    // every plan. The pricing page states the active outcome, so it flips at W1 step 4 with no release.
    bool TrialEndsOnFree,
    // W3 (D7, contracts §3): SMS per calendar month; null = unlimited, 0 = none (Free). Last because it has a default.
    int? MaxSmsPerMonth = null,
    // W1 S5a (contracts §2): the launch offer, null unless checkout charges it (always null on Free and in Stripe mode).
    PublicPlanOfferResponse? Offer = null,
    // CMP1: campaign emails per calendar month; null = unlimited, 0 = none. Exposed next to MaxSmsPerMonth; the
    // pricing page does not show it yet.
    int? MaxCampaignEmailsPerMonth = null,
    // D29 step 1: true when the pricing page may show "No contract. Cancel in the app any time. Export your clients,
    // appointments and payments." (config Pricing:ShowCancelExportLine, false unless set). The same on every plan, like
    // TrialEndsOnFree: a page-level switch carried on the response the page already loads, so no new anonymous endpoint.
    bool ShowCancelExportLine = false);
