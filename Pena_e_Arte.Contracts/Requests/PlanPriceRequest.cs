namespace Pena_e_Arte.Contracts.Requests;

// W9 (9 Dec 2026): StripePriceId is gone from the request. A browser tab on an older bundle still sends it; the
// extra JSON property is ignored, and the stored column is never written.
public record PlanPriceRequest(
    string Interval,
    decimal Price,
    bool IsActive = true);
