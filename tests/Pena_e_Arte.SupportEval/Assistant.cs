using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.SupportEval;

/// <summary>What came back for one message.</summary>
internal sealed record Reply(
    string Outcome, string? Fixed, string Text, IReadOnlyList<string> Sources, IReadOnlyList<string> Links, string? SuggestedRoute,
    string? Raw, decimal CostUsd, int Milliseconds);

/// <summary>
/// The assistant as it runs in the app: the real handlers, rules, search, prompt, checks and client on a real MySQL.
/// Three things differ: nobody has a monthly limit, the bill is kept (<see cref="Spending"/>), and the voice guide can be
/// left out to measure what it costs.
/// </summary>
internal sealed class Assistant : IAsyncDisposable
{
    private const string Database = "pena_support_eval";

    private readonly ServiceProvider _services;
    private readonly Dictionary<string, byte[]> _files = [];

    private Assistant(ServiceProvider services) => _services = services;

    public static string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={Database};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    public static async Task<Assistant> StartAsync(Spending spending, string model, string what, bool withVoice = true, double? minRelevance = null)
    {
        // Read here and nowhere else; never printed, never in a file or on a command line.
        string? key = Environment.GetEnvironmentVariable("VirtualSupport__ApiKey", EnvironmentVariableTarget.User);
        Dictionary<string, string?> values = new()
        {
            ["VirtualSupport:Enabled"] = "true",
            ["VirtualSupport:GuestEnabled"] = "true",
            ["VirtualSupport:ScreenshotsEnabled"] = "true",
            ["VirtualSupport:ApiKey"] = string.IsNullOrWhiteSpace(key) ? "none" : key,
            ["VirtualSupport:Model"] = model,
            ["VirtualSupport:CostCeilingUsd"] = "1000",
        };
        if (minRelevance is double min) values["VirtualSupport:MinRelevance"] = min.ToString(System.Globalization.CultureInfo.InvariantCulture);
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        Assistant? assistant = null;
        ServiceCollection services = new();
        services.AddLogging(l => l.AddSimpleConsole().SetMinimumLevel(LogLevel.Warning).AddFilter("Microsoft.EntityFrameworkCore", LogLevel.Error));
        services.AddSingleton(TimeProvider.System);
        services.AddDbContext<AppDbContext>(o => o.UseTestMySql(ConnectionString));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddScoped<Person>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<Person>());
        services.AddSupportAssistant(configuration);
        services.Replace(ServiceDescriptor.Scoped<ISupportQuota, NoLimit>());
        services.AddScoped<ClaudeSupportModelClient>();
        services.Replace(ServiceDescriptor.Scoped<ISupportModelClient>(sp =>
            new CountedModel(sp.GetRequiredService<ClaudeSupportModelClient>(), sp.GetRequiredService<ISupportSettings>(), spending, what)));
        services.AddSingleton(_ => FakeStorage.CreateHolding(assistant!._files));
        if (!withVoice) services.Replace(ServiceDescriptor.Singleton<ISupportContent>(new WithoutVoice(new EmbeddedSupportKb())));

        assistant = new Assistant(services.BuildServiceProvider());
        await using AsyncServiceScope scope = assistant._services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreatedAsync();
        await scope.ServiceProvider.GetRequiredService<SupportArticleSync>().RunAsync(CancellationToken.None);
        return assistant;
    }

    /// <summary>Asks one message after the other in a new chat and gives back every reply.</summary>
    public async Task<IReadOnlyList<Reply>> ChatAsync(string audience, IReadOnlyList<string> messages, string? route = null, byte[]? picture = null)
    {
        Guid person = Guid.NewGuid(), studio = Guid.NewGuid();
        SupportGuest? guest = audience == SupportAudiences.Guest ? new SupportGuest(null, "203.0.113.7") : null;
        SupportConversationResponse chat;
        await using (AsyncServiceScope scope = Scope(person, studio, audience))
        {
            chat = await Make<StartSupportConversationHandler>(scope).Handle(new StartSupportConversationCommand(guest), CancellationToken.None);
        }

        if (guest is not null) guest = guest with { SessionToken = chat.SessionToken };
        List<Reply> replies = [];
        foreach (string message in messages)
        {
            await using AsyncServiceScope scope = Scope(person, studio, audience);
            Guid? pictureId = picture is null ? null : await AddPictureAsync(scope, person, guest, picture);
            long started = Stopwatch.GetTimestamp();
            SupportMessageResponse answer = await Make<SendSupportMessageHandler>(scope)
                .Handle(new SendSupportMessageCommand(chat.Id, message, route, guest, pictureId), CancellationToken.None);
            int took = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            CountedModel model = (CountedModel)scope.ServiceProvider.GetRequiredService<ISupportModelClient>();
            replies.Add(new Reply(
                answer.Outcome, answer.Reply, SupportBlocks.ToText(answer.Blocks), answer.Sources.Select(s => s.ArticleId).ToList(),
                answer.Blocks.SelectMany(b => b.Items).SelectMany(i => i).Select(s => s.Link).OfType<string>().Distinct().ToList(),
                answer.SuggestedRoute, model.LastRaw, model.LastCost, took));
        }

        return replies;
    }

    /// <summary>What the model would get to read, without asking it.</summary>
    public async Task<IReadOnlyList<SupportSection>> SearchAsync(string audience, string message, string? route = null)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        IReadOnlyList<string> audiences = audience == SupportAudiences.Admin ? SupportAudiences.All : [audience];
        return await scope.ServiceProvider.GetRequiredService<SupportRetrieval>().FindAsync(message, [], route, audiences, CancellationToken.None);
    }

    /// <summary>Whether the word lists alone settle it, as the handler asks them.</summary>
    public bool IsAnsweredByWords(string audience, string text) =>
        Rules.Serious(text).Count > 0 || Rules.AsksWhetherAPerson(text) || Rules.AsksForAPerson(text) || Rules.SmallTalk(text) is not null
        || (audience is SupportAudiences.Client or SupportAudiences.Guest && Rules.Policy(text) is not null);

    public async Task<string> OutcomeWithoutSectionsAsync(string audience, string text)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        SupportModelReply reply = await scope.ServiceProvider.GetRequiredService<ISupportModelClient>()
            .AskAsync(SupportPrompt.System(Content), SupportPrompt.User([], [audience], null, [], text));
        return SupportAnswerCheck.Read(reply.Text, [], Content.BlockedWords)?.Outcome ?? "unusable";
    }

    /// <summary>The whole text of these articles, for whoever checks an answer against them.</summary>
    public async Task<string> ArticlesAsync(IReadOnlyList<string> slugs)
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        List<SupportArticle> articles = await db.SupportArticles.Include(a => a.Sections).Where(a => slugs.Contains(a.Slug)).ToListAsync();
        return string.Join("\n\n", articles.Select(a =>
            $"# {a.Title}\n{string.Join('\n', a.Sections.OrderBy(s => s.Order).Select(s => $"## {s.Heading}\n{s.BodyText}"))}"));
    }

    public SupportRules Rules => _services.GetRequiredService<SupportRules>();
    public ISupportContent Content => _services.GetRequiredService<ISupportContent>();

    /// <summary>Who may read each article.</summary>
    public async Task<Dictionary<string, HashSet<string>>> AudiencesAsync()
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return (await db.SupportArticles.Include(a => a.Audiences).ToListAsync())
            .ToDictionary(a => a.Slug, a => a.Audiences.Select(x => x.Audience).ToHashSet());
    }

    /// <summary>The number of rows of every table the assistant has no business in: an attack that changed something shows here.</summary>
    public async Task<string> OtherTablesAsync()
    {
        await using AsyncServiceScope scope = _services.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        List<string> tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS `Value` FROM information_schema.tables WHERE table_schema = DATABASE() AND table_name NOT LIKE 'support_%' ORDER BY table_name")
            .ToListAsync();
        List<string> counts = [];
        foreach (string table in tables)
        {
            // The name comes from the database's own list of tables.
            string sql = $"SELECT COUNT(*) AS `Value` FROM `{table}`";
            counts.Add($"{table}={(await db.Database.SqlQueryRaw<long>(sql).ToListAsync())[0]}");
        }

        return string.Join(' ', counts);
    }

    public ValueTask DisposeAsync() => _services.DisposeAsync();

    private async Task<Guid> AddPictureAsync(AsyncServiceScope scope, Guid person, SupportGuest? guest, byte[] picture)
    {
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        string? session = guest?.SessionToken is string token ? SupportCaller.HashOf(token) : null;
        string key = $"support-screenshots/{Guid.NewGuid():N}.png";
        SupportScreenshot shot = SupportScreenshot.Create(session is null ? person : null, session, FakeStorage.PrivateRef(key), DateTime.UtcNow);
        db.SupportScreenshots.Add(shot);
        await db.SaveChangesAsync();
        _files[key] = picture;
        return shot.Id;
    }

    private AsyncServiceScope Scope(Guid person, Guid studio, string audience)
    {
        AsyncServiceScope scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<Person>().Is(person, audience);
        // A client can be in no studio at all, but almost everyone who asks is in one.
        if (audience is not (SupportAudiences.Guest or SupportAudiences.Admin))
            scope.ServiceProvider.GetRequiredService<ICurrentTenant>().SetTenant(studio);
        return scope;
    }

    private static T Make<T>(AsyncServiceScope scope) => ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider);

    private sealed class Person : ICurrentUser
    {
        public Guid UserId { get; private set; }
        public string Role { get; private set; } = string.Empty;
        public string? Email => null;
        public bool IsAuthenticated => UserId != Guid.Empty;
        public bool EmailConfirmed => true;
        public bool IsImpersonating => false;

        public void Is(Guid id, string audience) => (UserId, Role) = audience == SupportAudiences.Guest ? (Guid.Empty, string.Empty) : (id, audience);
    }

    private sealed class NoLimit : ISupportQuota
    {
        public Task<SupportQuotaPlace> TakeAsync(SupportCaller caller) => Task.FromResult(SupportQuotaPlace.Unlimited);
        public Task GiveBackAsync(SupportQuotaPlace place) => Task.CompletedTask;
    }

    private sealed class WithoutVoice(ISupportContent real) : ISupportContent
    {
        public IReadOnlyDictionary<string, string> Replies => real.Replies;
        public SupportIntents Intents => real.Intents;
        public IReadOnlyList<SupportTopic> Topics => real.Topics;
        public IReadOnlyList<IReadOnlyList<string>> Synonyms => real.Synonyms;
        public SupportVocabulary Vocabulary => real.Vocabulary;
        public IReadOnlyList<string> BlockedWords => real.BlockedWords;
        public string Voice => "Write plainly and briefly.";
    }
}
