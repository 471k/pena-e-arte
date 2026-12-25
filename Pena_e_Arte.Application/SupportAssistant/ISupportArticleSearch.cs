using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>Reads the published articles. Both ways filter by audience in the SQL itself, so a section that isn't for the
/// person never leaves the database (D4).</summary>
public interface ISupportArticleSearch
{
    /// <summary>The sections with the highest full-text score for these words, at most <paramref name="take"/>.</summary>
    Task<IReadOnlyList<SupportSection>> SearchAsync(string words, IReadOnlyList<string> audiences, int take, CancellationToken ct);

    /// <summary>Sections by id, in the order asked. One that is archived, or not for these audiences, is left out.</summary>
    Task<IReadOnlyList<SupportSection>> ByIdsAsync(IReadOnlyList<Guid> ids, IReadOnlyList<string> audiences, CancellationToken ct);
}

public sealed record SupportSection(
    Guid Id, Guid ArticleId, string Slug, string Title, string Heading, IReadOnlyList<SupportBlock> Blocks,
    string? Route, IReadOnlyList<string> Targets, double Score)
{
    /// <summary>The article's keywords, for <see cref="SupportRelevance"/>. The model doesn't see them.</summary>
    public string Keywords { get; init; } = string.Empty;

    /// <summary>The TattooOS team is one of its readers. Everything else an admin finds only because they may read everything.</summary>
    public bool IsForAdmin { get; init; }

    /// <summary>The page this article can take someone to. A pattern with a <c>:id</c> in it leads nowhere by itself.</summary>
    public string? PageToShow => Route is not null && !Route.Contains(':') ? Route : null;
}
