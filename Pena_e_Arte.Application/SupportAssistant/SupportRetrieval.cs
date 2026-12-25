using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// Picks the parts of the articles the model gets to read. MySQL's full-text search finds the candidates among what the
/// person may read, <see cref="SupportRelevance"/> puts them in order; the page someone is on counts for a little more; a
/// short follow-up ("and for artists?") also brings what the last answer was made from. At most <see cref="Keep"/>
/// sections, at most <see cref="PerArticle"/> of one article.
/// </summary>
public sealed class SupportRetrieval(ISupportArticleSearch search, ISupportContent content, ISupportSettings settings)
{
    /// <summary>More than the 12 best: MySQL's order isn't good enough to throw the others away unseen.</summary>
    public const int Candidates = 40;
    public const int Keep = 6;
    public const int PerArticle = 3;
    public const double SamePageFactor = 1.5;

    /// <summary>An admin may read everything, and ten articles about a studio's payments would push out the one about the
    /// admin's own page. Theirs count for more; the others are still there for "how does a client cancel".</summary>
    public const double OwnPagesFactor = 1.5;

    /// <summary>A message with this many real words or fewer can't be searched on alone.</summary>
    public const int FewWords = 3;

    /// <summary>The second and third section of one article make room for another article that fits nearly as well.</summary>
    private static readonly double[] Again = [1, 0.8, 0.6];

    private readonly IReadOnlyList<IReadOnlyList<string>> _synonyms = content.Synonyms
        .Select(group => (IReadOnlyList<string>)group.Select(SupportText.Normalize).ToList())
        .ToList();

    /// <param name="history">The conversation so far, oldest first, without this message.</param>
    public async Task<IReadOnlyList<SupportSection>> FindAsync(
        string message, IReadOnlyList<SupportMessage> history, string? route, IReadOnlyList<string> audiences, CancellationToken ct)
    {
        IReadOnlyList<SupportSection> found = await SearchAsync(message, route, audiences, ct);
        SupportMessage? lastAnswer = history.LastOrDefault(m => m.Outcome == SupportOutcomes.Answered && m.CitedSectionIds.Count > 0);
        if (lastAnswer is null) return found;

        IReadOnlyList<SupportSection> cited = await search.ByIdsAsync(lastAnswer.CitedSectionIds, audiences, ct);
        IEnumerable<string> before = history.Where(m => m.Sender == SupportMessage.FromPerson).TakeLast(2).Select(m => m.Text);
        IReadOnlyList<SupportSection> together = await SearchAsync(string.Join(' ', before.Append(message)), route, audiences, ct);

        IEnumerable<SupportSection> inOrder = SupportQuestion.RealWords(message).Count <= FewWords
            ? cited.Concat(together).Concat(found)
            : found.Concat(cited).Concat(together);
        return inOrder.DistinctBy(s => s.Id).Take(Keep).ToList();
    }

    private async Task<IReadOnlyList<SupportSection>> SearchAsync(
        string message, string? route, IReadOnlyList<string> audiences, CancellationToken ct)
    {
        IReadOnlyList<SupportSubject> subjects = SupportQuestion.Subjects(message, _synonyms, content.Vocabulary);
        if (subjects.Count == 0) return [];

        bool isAdmin = audiences.Contains(SupportAudiences.Admin);
        string words = string.Join(' ', subjects.SelectMany(s => s.All).Distinct(StringComparer.Ordinal));
        IReadOnlyList<SupportSection> candidates = await search.SearchAsync(words, audiences, Candidates, ct);
        return candidates
            .Select(s => (Section: s, Fit: SupportRelevance.Of(s, subjects, content.Vocabulary)))
            .Where(x => x.Fit.Share >= settings.MinRelevance)
            .Select(x => x.Section with
            {
                Score = x.Fit.Score * (IsSamePage(x.Section.Route, route) ? SamePageFactor : 1) * (isAdmin && x.Section.IsForAdmin ? OwnPagesFactor : 1),
            })
            .GroupBy(s => s.ArticleId)
            .SelectMany(article => article.OrderByDescending(s => s.Score).Take(PerArticle).Select((s, i) => s with { Score = s.Score * Again[i] }))
            .OrderByDescending(s => s.Score)
            .Take(Keep)
            .ToList();
    }

    private static bool IsSamePage(string? articleRoute, string? route) =>
        articleRoute is not null && route is not null
        && string.Equals(articleRoute.Split('?', '#')[0].TrimEnd('/'), route.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}
