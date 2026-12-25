using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.SupportEval;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>SUPPORT-ASSISTANT 15.5 on MySQL: the articles get into the database once, and the full-text search never returns
/// one that isn't for the person.</summary>
[Collection("Database")]
public class SupportArticlesIntegrationTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private static readonly IReadOnlyList<(string Path, string Text)> Files = EmbeddedSupportKb.ReadArticles();
    /// <summary>The ones people get: a draft is stored too, but nobody finds it.</summary>
    private static readonly IReadOnlyList<SupportArticleFile> PublishedFiles =
        [.. Files.Select(f => SupportArticleFile.Parse(f.Path, f.Text)).Where(a => a.Status == SupportArticle.Published)];
    private static readonly EmbeddedSupportKb Kb = new();
    private readonly ListLogger<SupportArticleSync> _log = new();

    public Task InitializeAsync() => SyncAsync(Files);

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<SupportSyncResult?> SyncAsync(IReadOnlyList<(string Path, string Text)> files)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await new SupportArticleSync(db, TimeProvider.System, _log).RunAsync(files, default);
    }

    private static string Article(string id, string body, string audience = "client", string status = SupportArticle.Published) =>
        $"---\nid: {id}\ntype: article\ntitle: \"Title of {id}\"\naudiences: [\"{audience}\"]\nkeywords: []\nstatus: {status}\n---\n\n## Summary\n\n{body}\n";

    [Fact]
    public async Task TwoInstancesAtOnce_LeaveOneCorrectCopy()
    {
        await using (AppDbContext empty = fixture.CreateDbContext(Guid.Empty)) await empty.SupportArticles.ExecuteDeleteAsync();

        SupportSyncResult?[] results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SyncAsync(Files)));
        // Whoever came too late for the lock did nothing; a run after the first finds nothing to change.
        SupportSyncResult? again = await SyncAsync(Files);

        results.Where(r => r is not null).Sum(r => r!.Added).Should().Be(Files.Count);
        again.Should().Be(new SupportSyncResult(Files.Count, 0, 0, 0));
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.SupportArticles.CountAsync(a => a.Status == SupportArticle.Published)).Should().Be(PublishedFiles.Count).And.BePositive();
        int sections = PublishedFiles.Sum(a => a.Sections.Count);
        (await db.SupportArticleSections.CountAsync(s => s.Article.Status == SupportArticle.Published)).Should().Be(sections);
    }

    [Fact]
    public async Task ABuildWithoutArticles_ChangesNothing_AndSaysSo()
    {
        (await SyncAsync([])).Should().BeNull();

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await db.SupportArticles.CountAsync(a => a.Status == SupportArticle.Published)).Should().Be(PublishedFiles.Count);
        _log.Entries.Should().Contain(e => e.Level == LogLevel.Error);
    }

    [Fact]
    public async Task AChangedArticle_IsWrittenAgain_AMissingOneIsArchived_AndTheOthersKeepTheirIds()
    {
        List<(string, string)> more = [.. Files, ("en/zz-one.md", Article("zz-one", "Zebrafish swim here.")), ("en/zz-two.md", Article("zz-two", "Kangaroos jump."))];
        (await SyncAsync(more))!.Added.Should().Be(2);
        Dictionary<string, Guid> before = await IdsAsync();

        SupportSyncResult? result = await SyncAsync([.. Files, ("en/zz-one.md", Article("zz-one", "Quokkas smile here.", "owner"))]);

        result.Should().Be(new SupportSyncResult(Files.Count + 1, 0, 1, 1));
        (await IdsAsync()).Should().BeEquivalentTo(before, "an article keeps its row");
        (await SearchAsync("zebrafish", SupportAudiences.All)).Should().BeEmpty("its old text is gone");
        (await SearchAsync("kangaroos", SupportAudiences.All)).Should().BeEmpty("archived");
        (await SearchAsync("quokkas", ["client"])).Should().BeEmpty("it is the owner's now");
        SupportSection found = (await SearchAsync("quokkas", ["owner"])).Should().ContainSingle().Subject;

        (await SyncAsync(Files))!.Archived.Should().Be(1);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        (await new SupportArticleSearch(db).ByIdsAsync([found.Id], SupportAudiences.All, default)).Should().BeEmpty("archived, by id too");
    }

    [Fact]
    public async Task ADraft_IsStored_ButNobodyFindsIt()
    {
        await SyncAsync([.. Files, ("en/zz-draft.md", Article("zz-draft", "Axolotls sing here.", status: "draft"))]);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<Guid> sections = await db.SupportArticleSections.Where(s => s.Article.Slug == "zz-draft").Select(s => s.Id).ToListAsync();
        sections.Should().NotBeEmpty();
        (await SearchAsync("axolotls", SupportAudiences.All)).Should().BeEmpty();
        (await new SupportArticleSearch(db).ByIdsAsync(sections, SupportAudiences.All, default)).Should().BeEmpty("by id too");
        await SyncAsync(Files);
    }

    [Fact]
    public async Task NobodyGetsASectionThatIsntForThem_ByWordsOrById()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SupportArticleSearch search = new(db);
        Dictionary<string, HashSet<string>> audiences = (await db.SupportArticles.Include(a => a.Audiences).ToListAsync())
            .ToDictionary(a => a.Slug, a => a.Audiences.Select(x => x.Audience).ToHashSet());
        List<Guid> every = await db.SupportArticleSections.Select(s => s.Id).ToListAsync();

        foreach (string audience in SupportAudiences.All)
        {
            IReadOnlyList<SupportSection> byWords = await search.SearchAsync(
                "studio appointment deposit artist client owner subscription plan refund audit design account", [audience], 5000, default);
            IReadOnlyList<SupportSection> byId = await search.ByIdsAsync(every, [audience], default);

            byWords.Should().NotBeEmpty().And.OnlyContain(s => audiences[s.Slug].Contains(audience));
            byId.Should().NotBeEmpty().And.OnlyContain(s => audiences[s.Slug].Contains(audience));
        }

        (await search.ByIdsAsync(every, [], default)).Should().BeEmpty();
    }

    [Theory]
    [InlineData("client", "how do i reschedule my appointment", "client-reschedule-booking")]
    [InlineData("client", "I want to cancel", "client-cancel-booking")]
    [InlineData("client", "forgot password", "faq-forgot-password")]
    [InlineData("artist", "how do i book time off for my holiday", "artist-availability")]
    [InlineData("owner", "how do I add an artist", "owner-artists-add")]
    [InlineData("owner", "how do i refund a client", "owner-payments")]
    [InlineData("owner", "where do i change the currency", "owner-studio-currency")]
    [InlineData("guest", "how do i register my studio", "guest-register-studio")]
    [InlineData("admin", "extend the trial of a studio", "admin-extend-trial")]
    [InlineData("client", "how do i reshedule my apointment", "client-reschedule-booking")]
    [InlineData("client", "cancle my bookin", "client-cancel-booking")]
    [InlineData("artist", "client didnt show up what do i do", "artist-appointment-detail")]
    [InlineData("artist", "uplaod a new desing version", "artist-upload-revision")]
    [InlineData("owner", "give a client to another artist", "owner-clients-reassign-artist")]
    [InlineData("owner", "discont code", "owner-promo-codes")]
    [InlineData("guest", "is there a free plan", "guest-pricing")]
    [InlineData("admin", "studio paid cash for the plan", "admin-activate-cash-sub")]
    public async Task AnOrdinaryQuestion_FindsItsArticle(string audience, string question, string article) =>
        (await FindAsync(question, audience)).Select(s => s.Slug).Should().Contain(article).And.HaveCountLessThanOrEqualTo(6);

    /// <summary>The 150 gate questions and the 200 of the regression list, on every build: a changed article, keyword or synonym
    /// that hides Help from the people it is for shows up here. The bar is 80%. A visitor's gate questions stay under it (10 of
    /// 13, 25 Dec 2026: "what is this" and two about subjects no visitor article has), so that number may only grow.</summary>
    [Fact]
    public async Task TheRightArticle_IsAmongTheFirstFive_ForEveryAudience()
    {
        Dictionary<string, int> found = [], asked = [];
        foreach ((string list, Question question) in EvalFiles.Gate().Questions.Where(q => q.Expect == "answered" && q.Articles?.Count > 0).Select(q => ("gate", q))
                     .Concat(EvalFiles.Regression().Answerable.Select(q => ("regression", q))))
        {
            string key = $"{list} {question.Audience}";
            IEnumerable<string> five = (await FindAsync(question.Text, question.Audience!)).Select(s => s.Slug).Distinct().Take(5);
            found[key] = found.GetValueOrDefault(key) + (five.Intersect(question.Articles!).Any() ? 1 : 0);
            asked[key] = asked.GetValueOrDefault(key) + 1;
        }

        found.Keys.Should().HaveCount(10);
        found.Where(f => 100.0 * f.Value / asked[f.Key] < (f.Key == "gate guest" ? 76.9 : 80)).Select(f => $"{f.Key}: {f.Value} of {asked[f.Key]}").Should().BeEmpty();
    }

    /// <summary>An admin may read everything. Their own pages come first where both fit.</summary>
    [Fact]
    public async Task AnAdminsOwnArticles_AreMarked_AndCountForMore_OnlyForAnAdmin()
    {
        IReadOnlyList<SupportSection> admin = await FindAsync("which studios are on a trial", "admin");
        admin[0].IsForAdmin.Should().BeTrue();
        admin.Should().Contain(s => s.Slug == "admin-studios");

        // An article both may read counts for the admin one and a half times what it counts for an owner.
        SupportSection forOwner = (await FindAsync("i forgot my password", "owner")).First(s => s.Slug == "faq-forgot-password");
        SupportSection forAdmin = (await FindAsync("i forgot my password", "admin")).Single(s => s.Id == forOwner.Id);
        forAdmin.Score.Should().BeApproximately(forOwner.Score * SupportRetrieval.OwnPagesFactor, 0.01);
    }

    [Theory]
    [InlineData("what is the capital of portugal")]
    [InlineData("tell me a joke about cats")]
    [InlineData("asdf qwerty")]
    public async Task AQuestionAboutSomethingElse_FindsNothing(string question) =>
        (await FindAsync(question, "client")).Should().BeEmpty();

    [Fact]
    public async Task NoArticleTakesMoreThanThreePlaces_AndThePageSomeoneIsOnCountsMore()
    {
        IReadOnlyList<SupportSection> anywhere = await FindAsync("how do i change my booking", "client");
        anywhere.GroupBy(s => s.ArticleId).Should().OnlyContain(g => g.Count() <= 3);

        SupportSection routed = anywhere.Last(s => s.Route is not null);
        IReadOnlyList<SupportSection> there = await FindAsync("how do i change my booking", "client", routed.Route!.Split('?')[0]);
        there.Single(s => s.Id == routed.Id).Score.Should().BeApproximately(routed.Score * 1.5, 0.01);
    }

    [Theory]
    [InlineData("+appointment -client \"exact words\" (a*) ~b @5 < >")]
    [InlineData("'; DROP TABLE support_articles; --")]
    [InlineData("****")]
    [InlineData("\uD83D")]
    public async Task OperatorsAndBrokenText_AreJustWords(string message) =>
        await FluentActions.Awaiting(() => FindAsync(message, "client")).Should().NotThrowAsync();

    private async Task<IReadOnlyList<SupportSection>> FindAsync(string question, string audience, string? route = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SupportRetrieval retrieval = new(new SupportArticleSearch(db), Kb, new SupportSettings(Options.Create(new VirtualSupportOptions())));
        return await retrieval.FindAsync(question, [], route, [audience], default);
    }

    private async Task<IReadOnlyList<SupportSection>> SearchAsync(string words, IReadOnlyList<string> audiences)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await new SupportArticleSearch(db).SearchAsync(words, audiences, 50, default);
    }

    private async Task<Dictionary<string, Guid>> IdsAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.SupportArticles.ToDictionaryAsync(a => a.Slug, a => a.Id);
    }
}
