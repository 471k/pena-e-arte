using System.Globalization;
using System.Text;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses.Public;

namespace Pena_e_Arte.Application.Public.Queries;

/// <summary>
/// The artist suggestions under Home's and Discover's one search field (REDESIGN-INK P2). <see cref="Q"/> is the
/// part of the typed text the field's parser didn't read as a style or a city (an artist's name, "sleeve").
/// </summary>
public record GetSearchSuggestionsQuery(string Q) : IRequest<SearchSuggestionsResponse>;

public class GetSearchSuggestionsHandler(IAppDbContext db)
    : IRequestHandler<GetSearchSuggestionsQuery, SearchSuggestionsResponse>
{
    public const int MaxResults = 5;
    private const int MaxWords = 5;

    public async Task<SearchSuggestionsResponse> Handle(GetSearchSuggestionsQuery query, CancellationToken ct)
    {
        // The feed's Search rule (GetPortfolioFeedQuery): a case-insensitive "contains" on the first name, the
        // last name and the specializations. Here every typed word must match one of them, so "ana sleeve" narrows
        // instead of widening; accents are ignored on both sides ("cela" finds "Çela"). The text is never logged.
        List<string> words = Fold(query.Q)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct()
            .Take(MaxWords)
            .ToList();
        if (words.Count == 0) return new SearchSuggestionsResponse([]);

        // Approved: public discovery, no tenant scope (architecture.md "IgnoreQueryFilters() Approved Usages" #67).
        // The artist rule is the public artist page's (a slug, not deleted); the studio rule is the nearby list's
        // (active, published, listed on Discover). Specializations is a JSON-converted column EF can't search in
        // SQL, so the listed artists' public fields are read first and matched here, as the feed does. Known
        // limitation, as the feed's: no index helps a "contains"; revisit with full-text search if it gets hot.
        List<ListedArtist> listed = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.DeletedAt == null && a.Slug != null && a.Slug != "")
            .Where(a => db.Studios.Any(s => s.Id == a.StudioId && s.IsActive && s.IsPublished && s.ListedOnDiscover))
            .Select(a => new ListedArtist(a.FirstName, a.LastName, a.Slug!, a.Specializations, a.StudioId))
            .ToListAsync(ct);

        List<ListedArtist> matches = listed
            .Where(a =>
            {
                string first = Fold(a.FirstName);
                string last = Fold(a.LastName);
                List<string> specializations = a.Specializations.Select(Fold).ToList();
                return words.All(w => first.Contains(w, StringComparison.Ordinal)
                                      || last.Contains(w, StringComparison.Ordinal)
                                      || specializations.Any(s => s.Contains(w, StringComparison.Ordinal)));
            })
            .OrderBy(a => a.FirstName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.LastName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.Slug, StringComparer.Ordinal)
            .Take(MaxResults)
            .ToList();
        if (matches.Count == 0) return new SearchSuggestionsResponse([]);

        List<Guid> studioIds = matches.Select(a => a.StudioId).Distinct().ToList();
        Dictionary<Guid, (string Name, string City)> studios = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => studioIds.Contains(s.Id))
            .Select(s => new { s.Id, s.Name, s.City })
            .ToDictionaryAsync(s => s.Id, s => (s.Name, s.City), ct);

        List<ArtistSuggestion> artists = matches
            .Select(a => new ArtistSuggestion(
                $"{a.FirstName} {a.LastName}".Trim(),
                a.Slug,
                studios[a.StudioId].Name,
                studios[a.StudioId].City,
                a.Specializations))
            .ToList();
        return new SearchSuggestionsResponse(artists);
    }

    private sealed record ListedArtist(string FirstName, string LastName, string Slug, List<string> Specializations, Guid StudioId);

    /// <summary>Lower case, accents dropped ("Ç" and "ë" match "c" and "e"), spaces collapsed.</summary>
    public static string Fold(string text)
    {
        string decomposed = text.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        StringBuilder sb = new(decomposed.Length);
        bool lastWasSpace = false;
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            bool isSpace = char.IsWhiteSpace(c);
            if (isSpace && lastWasSpace) continue;
            sb.Append(isSpace ? ' ' : c);
            lastWasSpace = isSpace;
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
