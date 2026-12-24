using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>
/// Copies the embedded articles into the database when the API starts, in every environment (Program.cs, next to the
/// plans). Only what changed is written, decided by hash; an article whose file is gone is archived, never deleted.
/// Several pods start together, so one of them takes a named lock and the others go on without waiting.
/// </summary>
public sealed class SupportArticleSync(AppDbContext db, TimeProvider clock, ILogger<SupportArticleSync> logger)
{
    /// <returns>What was done, or null when another pod is at it or there is nothing to read.</returns>
    public Task<SupportSyncResult?> RunAsync(CancellationToken ct) => RunAsync(EmbeddedSupportKb.ReadArticles(), ct);

    internal async Task<SupportSyncResult?> RunAsync(IReadOnlyList<(string Path, string Text)> files, CancellationToken ct)
    {
        if (files.Count == 0)
        {
            // An empty build must not empty the Help the running version answers from.
            logger.LogError("No Help articles are embedded in this build; the assistant's articles stay as they are");
            return null;
        }

        List<SupportArticleFile> articles = files.Select(f => SupportArticleFile.Parse(f.Path, f.Text)).ToList();

        // The lock belongs to the connection, so the same one stays open until it is given back.
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            // The name holds the database: MySQL keeps these locks for the whole server.
            if (await ScalarAsync("SELECT GET_LOCK(LEFT(CONCAT('support-kb:', DATABASE()), 64), 0)", ct) != 1)
            {
                logger.LogInformation("Help articles: another instance is writing them");
                return null;
            }

            try
            {
                return await WriteAsync(articles, ct);
            }
            finally
            {
                await ScalarAsync("SELECT RELEASE_LOCK(LEFT(CONCAT('support-kb:', DATABASE()), 64))", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private async Task<SupportSyncResult> WriteAsync(List<SupportArticleFile> files, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Dictionary<string, SupportArticle> stored = await db.SupportArticles
            .Include(a => a.Audiences)
            .ToDictionaryAsync(a => a.Slug, StringComparer.Ordinal, ct);

        int added = 0, updated = 0, archived = 0;
        foreach (SupportArticleFile file in files)
        {
            if (!stored.TryGetValue(file.Slug, out SupportArticle? article))
            {
                article = new SupportArticle { Slug = file.Slug };
                db.SupportArticles.Add(article);
                added++;
            }
            else if (article.ContentHash == file.ContentHash && article.Status == file.Status) continue;
            else
            {
                await db.Entry(article).Collection(a => a.Sections).LoadAsync(ct);
                updated++;
            }

            article.Type = file.Type;
            article.Status = file.Status;
            article.Route = file.Route;
            article.Title = file.Title;
            article.Keywords = [.. file.Keywords];
            article.Related = [.. file.Related];
            article.Targets = [.. file.Targets];
            article.ContentHash = file.ContentHash;
            article.UpdatedAt = now;
            article.Audiences.RemoveAll(a => !file.Audiences.Contains(a.Audience));
            foreach (string audience in file.Audiences.Where(name => article.Audiences.All(a => a.Audience != name)))
                article.Audiences.Add(new SupportArticleAudience { ArticleId = article.Id, Audience = audience });

            db.SupportArticleSections.RemoveRange(article.Sections);
            db.SupportArticleSections.AddRange(file.Sections.Select((section, order) => new SupportArticleSection
            {
                ArticleId = article.Id,
                Order = order,
                Heading = section.Heading,
                Title = file.Title,
                Keywords = string.Join(", ", file.Keywords),
                BodyText = SupportBlocks.ToText(section.Blocks),
                BlocksJson = SupportBlocks.Write(section.Blocks),
            }));
        }

        HashSet<string> present = files.Select(f => f.Slug).ToHashSet(StringComparer.Ordinal);
        foreach (SupportArticle gone in stored.Values.Where(a => !present.Contains(a.Slug) && a.Status != SupportArticle.Archived))
        {
            gone.Status = SupportArticle.Archived;
            gone.UpdatedAt = now;
            archived++;
        }

        // One save, one transaction: the search sees the old articles or the new ones, never half of each.
        await db.SaveChangesAsync(ct);
        SupportSyncResult result = new(files.Count, added, updated, archived);
        logger.LogInformation("Help articles: {Articles} in this build, {Added} added, {Updated} updated, {Archived} archived",
            result.Articles, result.Added, result.Updated, result.Archived);
        return result;
    }

    private async Task<long> ScalarAsync(string sql, CancellationToken ct)
    {
        await using DbCommand command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.CommandType = CommandType.Text;
        object? value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? 0 : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }
}

public sealed record SupportSyncResult(int Articles, int Added, int Updated, int Archived);
