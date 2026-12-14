namespace Pena_e_Arte.Contracts.Responses;

/// <param name="PhotoUrls">The stored references, to send back when the record is edited. They can't be opened.</param>
/// <param name="PhotoDisplayUrls">What the page shows, in the same order: links that open for 15 minutes. The server
/// refuses one sent back in <paramref name="PhotoUrls"/>.</param>
public record TattooRecordResponse(
    Guid Id,
    Guid ClientId,
    Guid ArtistId,
    Guid? AppointmentId,
    string Description,
    string BodyLocation,
    List<string> PhotoUrls,
    List<string> PhotoDisplayUrls,
    DateTime CompletedAt,
    DateTime CreatedAt);
