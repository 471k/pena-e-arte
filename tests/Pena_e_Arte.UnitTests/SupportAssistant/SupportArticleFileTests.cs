using FluentAssertions;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>The articles as the server reads them. <c>frontend/scripts/kb/kb.ts</c> is the other reader of the same files.</summary>
public class SupportArticleFileTests
{
    [Fact]
    public void EveryArticleInTheRepository_IsEmbedded_AndCanBeRead()
    {
        string[] files = Directory.GetFiles(Path.Combine(FindRepoRoot(), "support-kb", "en"), "*.md");
        IReadOnlyList<(string Path, string Text)> embedded = EmbeddedSupportKb.ReadArticles();
        List<SupportArticleFile> articles = embedded.Select(a => SupportArticleFile.Parse(a.Path, a.Text)).ToList();

        files.Should().NotBeEmpty();
        articles.Should().HaveCount(files.Length);
        articles.Select(a => a.Slug).Should().BeEquivalentTo(files.Select(Path.GetFileNameWithoutExtension));
        articles.Should().OnlyContain(a => a.Title.Length > 0 && a.Audiences.Count > 0 && a.Sections.Count > 0
            && a.Audiences.All(name => SupportAudiences.All.Contains(name)) && a.ContentHash.Length == 64);
        articles.SelectMany(a => a.Sections).SelectMany(s => s.Blocks).SelectMany(b => b.Items)
            .Should().OnlyContain(item => item.Count > 0 && item.All(span => span.Text.Length > 0));
        articles.SelectMany(a => a.Sections).Should().OnlyContain(s => Words(s) <= SupportArticleFile.MaxSectionWords || s.Blocks[0].Items.Count == 1);
    }

    [Fact]
    public void TheTestQuestions_NeverShip() =>
        typeof(EmbeddedSupportKb).Assembly.GetManifestResourceNames().Should().NotContain(name => name.Contains("eval"));

    [Fact]
    public void AnArticle_IsReadPartByPart()
    {
        SupportArticleFile article = SupportArticleFile.Parse("en/move-it.md", """
            ---
            id: move-it
            type: article
            title: "Move \"it\""
            topic: "Designs"
            audiences: ["client", "owner"]
            route: "/book"
            keywords: ["move", "a, b"]
            status: published
            targets: ["move-button"]
            ---

            ## Summary

            Short, with a \*star\*.

            ## Steps

            1. Open **My bookings**.
            2. Read [the rules](/rules).

            ## Tips

            - One.
            """.Replace("\r\n", "\n"));

        (article.Slug, article.Title, article.Route, article.Status).Should().Be(("move-it", "Move \"it\"", "/book", "published"));
        article.Audiences.Should().Equal("client", "owner");
        article.Keywords.Should().Equal("move", "a, b");
        article.Related.Should().BeEmpty();
        article.Targets.Should().Equal("move-button");
        article.Sections.Select(s => s.Heading).Should().Equal("Summary", "Steps", "Tips");
        SupportBlocks.ToText(article.Sections[0].Blocks).Should().Be("Short, with a *star*.");
        article.Sections[1].Blocks.Should().ContainSingle().Which.Should().BeEquivalentTo(new SupportBlock(SupportBlocks.Steps,
        [
            [new SupportSpan("Open ", false, null), new SupportSpan("My bookings", true, null), new SupportSpan(".", false, null)],
            [new SupportSpan("Read ", false, null), new SupportSpan("the rules", false, "/rules"), new SupportSpan(".", false, null)],
        ]));
    }

    [Fact]
    public void ALongList_IsCutBetweenTwoSteps_AndNothingIsLost()
    {
        List<string> steps = Enumerable.Range(1, 30).Select(i => $"{i}. {string.Join(' ', Enumerable.Repeat($"word{i}", 50))}").ToList();
        SupportArticleFile article = SupportArticleFile.Parse("en/long.md",
            "---\nid: long\ntype: article\ntitle: \"Long\"\naudiences: [\"client\"]\nstatus: published\n---\n\n## Steps\n\n" + string.Join('\n', steps) + "\n");

        article.Sections.Should().HaveCount(4).And.OnlyContain(s => Words(s) <= SupportArticleFile.MaxSectionWords);
        article.Sections.Select(s => s.Heading).Should().Equal("Steps", "Steps (from step 9)", "Steps (from step 17)", "Steps (from step 25)");
        article.Sections.SelectMany(s => s.Blocks[0].Items).Select(i => i[0].Text.Split(' ')[0]).Should().Equal(Enumerable.Range(1, 30).Select(i => $"word{i}"));
    }

    [Theory]
    [InlineData("no front matter")]
    [InlineData("---\nid: x\n---\n")]
    [InlineData("---\nid: x\ntype: article\ntitle: \"X\"\naudiences: [\"client\"]\nstatus: published\n---\n\n## Summary\n\nAn **open end.\n")]
    public void AFileThatCantBeRead_NamesItself(string text) =>
        FluentActions.Invoking(() => SupportArticleFile.Parse("en/x.md", text)).Should().Throw<InvalidOperationException>().WithMessage("*en/x.md*");

    private static int Words(SupportSectionText section) =>
        section.Blocks.SelectMany(b => b.Items).Sum(i => string.Concat(i.Select(s => s.Text)).Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
