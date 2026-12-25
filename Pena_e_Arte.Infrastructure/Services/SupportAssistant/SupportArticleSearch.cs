using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>The full-text search over <c>support_article_sections</c>. "Published" and "for this audience" stand in the
/// statement itself, once, in <see cref="Readable"/>.</summary>
public sealed class SupportArticleSearch(AppDbContext db) : ISupportArticleSearch
{
    public async Task<IReadOnlyList<SupportSection>> SearchAsync(
        string words, IReadOnlyList<string> audiences, int take, CancellationToken ct)
    {
        List<Row> rows = await Readable(audiences)
            .Select(s => new
            {
                Section = s,
                Score = EF.Functions.Match(new[] { s.Title, s.Heading, s.BodyText, s.Keywords }, words, MySqlMatchSearchMode.NaturalLanguage),
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).ThenBy(x => x.Section.Article.Slug).ThenBy(x => x.Section.Order)
            .Take(take)
            .Select(x => new Row(
                x.Section.Id, x.Section.ArticleId, x.Section.Article.Slug, x.Section.Title, x.Section.Heading, x.Section.BlocksJson,
                x.Section.Article.Route, x.Section.Article.Targets, x.Section.Keywords,
                x.Section.Article.Audiences.Any(a => a.Audience == SupportAudiences.Admin), x.Score))
            .ToListAsync(ct);
        return rows.Select(ToSection).ToList();
    }

    public async Task<IReadOnlyList<SupportSection>> ByIdsAsync(
        IReadOnlyList<Guid> ids, IReadOnlyList<string> audiences, CancellationToken ct)
    {
        List<Row> rows = await Readable(audiences)
            .Where(s => ids.Contains(s.Id))
            .Select(s => new Row(
                s.Id, s.ArticleId, s.Article.Slug, s.Title, s.Heading, s.BlocksJson, s.Article.Route, s.Article.Targets, s.Keywords,
                s.Article.Audiences.Any(a => a.Audience == SupportAudiences.Admin), 0d))
            .ToListAsync(ct);
        return rows.OrderBy(r => ids.ToList().IndexOf(r.Id)).Select(ToSection).ToList();
    }

    private IQueryable<SupportArticleSection> Readable(IReadOnlyList<string> audiences) =>
        db.SupportArticleSections.AsNoTracking()
            .Where(s => s.Article.Status == SupportArticle.Published && s.Article.Audiences.Any(a => audiences.Contains(a.Audience)));

    private static SupportSection ToSection(Row r) =>
        new(r.Id, r.ArticleId, r.Slug, r.Title, r.Heading, SupportBlocks.Read(r.BlocksJson), r.Route, r.Targets, r.Score)
        {
            Keywords = r.Keywords,
            IsForAdmin = r.IsForAdmin,
        };

    private sealed record Row(
        Guid Id, Guid ArticleId, string Slug, string Title, string Heading, string BlocksJson, string? Route, List<string> Targets,
        string Keywords, bool IsForAdmin, double Score);
}
