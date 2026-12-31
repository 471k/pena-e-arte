namespace Pena_e_Arte.Contracts.Responses;

public record StudioResponse(
    Guid Id,
    string Name,
    string Slug,
    string City,
    double Latitude,
    double Longitude,
    bool ShowPlatformBranding,
    bool AllowBrandingRemoval,
    bool AllowApiAccess,
    DateTime TrialExpiresAt,
    DateTime CreatedAt,
    bool IsActive,
    DateTime? SlugLockedAt,
    string? PhoneNumber = null,
    string? InstagramHandle = null,
    string? Nipt = null,
    bool IsSolo = false,
    bool IsPublished = true,
    string Timezone = "Europe/Tirane",
    string? SubscriptionStatus = null,
    DateTime? PastDueSince = null,
    string? AddressLine1 = null,
    string? AddressLine2 = null,
    string? PostalCode = null,
    string CountryCode = "",
    string Currency = "",
    bool CurrencyLocked = false,
    // W1 S3: true when a past-due subscription keeps full access (billed by card through POK, which retries), the
    // same rule as TenantMiddleware's pass-through. The owner sees a warning banner instead of a suspension.
    bool PastDueKeepsAccess = false,
    // W1 S4 (S4-8): while PastDueKeepsAccess, when POK tries the card again (UTC); null when unknown. The owner's banner.
    DateTime? PokNextRetryAt = null,
    // The owner's choice (Studio Settings): offered on Discover, the Studio Map and the sitemap, or reachable by
    // direct link only.
    bool ListedOnDiscover = true,
    // Whether Discover shows the studio now, by Discover's own rule. Only the admin's detail read works it out; null
    // everywhere else, so that "not worked out" never reads as "not shown".
    bool? IsOnDiscover = null);
