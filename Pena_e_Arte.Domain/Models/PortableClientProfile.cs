namespace Pena_e_Arte.Domain.Models;

/// <summary>
/// What an artist at any studio sees of a client who opted in to sharing. RUN14 (Phi, 16 Dec, D4): the body map is
/// not part of it; it is health-adjacent data with no consent of its own. Each tattoo record still names where that
/// tattoo is, as part of the history the client chose to share.
/// </summary>
public record PortableClientProfile(
    string DisplayName,
    IReadOnlyList<PortableTattooRecord> TattooHistory);
