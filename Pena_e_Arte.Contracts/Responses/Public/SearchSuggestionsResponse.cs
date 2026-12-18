namespace Pena_e_Arte.Contracts.Responses.Public;

/// <summary>
/// GET /api/v1/public/search/suggestions (REDESIGN-INK P2). Artists only: the search box builds the other
/// suggestions (the full search, the style alone, the city alone) from its own parser, without the network.
/// </summary>
public record SearchSuggestionsResponse(List<ArtistSuggestion> Artists);

/// <summary>Only what the public artist page already shows: no id, no email, no contact detail.</summary>
public record ArtistSuggestion(
    string Name,
    string Slug,
    string StudioName,
    string City,
    List<string> Specializations);
