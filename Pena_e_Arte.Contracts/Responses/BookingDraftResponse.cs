namespace Pena_e_Arte.Contracts.Responses;

public record BookingDraftResponse(
    string Payload,
    List<BookingDraftImageResponse> Images,
    DateTime SavedAt,
    DateTime ExpiresAt);

/// <param name="Url">The stored reference. The form sends it back when it saves or books; it can't be opened.</param>
/// <param name="DisplayUrl">What the page shows: a link that opens for 15 minutes. The server refuses it as a
/// <paramref name="Url"/>.</param>
public record BookingDraftImageResponse(string Url, string Category, string DisplayUrl);
