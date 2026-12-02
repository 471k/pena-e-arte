namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// C03 (slice 7): bookable starts, a preview and not a reservation. Days are studio-local dates; starts are UTC
/// instants to show on the studio's clock. NextAvailable is the first start at or after From within 60 days, or null.
/// LatestStart: when the 50-day card-deposit rule limits this booking or move (POK's 55-day refund window), the latest
/// start allowed (UTC); no start after it is listed, and the page checks a typed time against it. Null = no limit.
/// </summary>
public record AvailableSlotsResponse(
    DateOnly From,
    DateOnly To,
    int DurationMinutes,
    int StepMinutes,
    IReadOnlyList<AvailableSlotsDayResponse> Days,
    DateTime? NextAvailable,
    DateTime? LatestStart = null);

public record AvailableSlotsDayResponse(DateOnly Date, IReadOnlyList<DateTime> Starts);
