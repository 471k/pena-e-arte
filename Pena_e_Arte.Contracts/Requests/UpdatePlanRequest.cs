namespace Pena_e_Arte.Contracts.Requests;

public record UpdatePlanRequest(
    string Name,
    int YearlyDiscountPercent,
    List<PlanPriceRequest> Prices,
    bool AllowBrandingRemoval = false,
    int? MaxArtists = null,
    int? MaxAppointmentsPerMonth = null,
    int? MaxNotificationsPerMonth = null,
    int? MaxStorageGb = null,
    int? MaxLocations = null,
    bool AllowApiAccess = false,
    bool PrioritySupport = false,
    bool AllowMarketingCampaigns = false,
    // W3 (D7): SMS per calendar month; null = unlimited, 0 = none (Free). Replaces MaxNotificationsPerMonth.
    int? MaxSmsPerMonth = null,
    // CMP1: campaign emails per calendar month; null = unlimited, 0 = none. Optional: an older admin tab omits it.
    int? MaxCampaignEmailsPerMonth = null);
