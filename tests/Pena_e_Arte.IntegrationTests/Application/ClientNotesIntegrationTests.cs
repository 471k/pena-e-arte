using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.ClientNotes.Commands;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.ExternalApi.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>MESSAGES-REST P4 on a real MySQL: team notes stay in their studio, go with the client's data and come back with a
/// cancelled request, and nothing that a client or an outside program can ask for has them.</summary>
[Collection("Database")]
public class ClientNotesIntegrationTests(DatabaseFixture fixture)
{
    private const string Marker = "marker-text-only-for-the-team";
    private static readonly IIdentityService NoOpIdentity = Substitute.For<IIdentityService>();

    [Fact]
    public async Task ANote_IsReadInItsOwnStudioOnly()
    {
        Seeded s = await SeedAsync(login: null);

        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
            (await ListAsync(db, s.Client)).Should().ContainSingle().Which.Body.Should().Be(Marker);
        await using AppDbContext elsewhere = fixture.CreateDbContext(Guid.NewGuid());
        await FluentActions.Awaiting(() => ListAsync(elsewhere, s.Client)).Should().ThrowAsync<NotFoundException>();
        (await elsewhere.ClientNotes.AnyAsync(n => n.Id == s.Note)).Should().BeFalse("the studio filter holds without the handler too");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]  // added by the studio, never had an account
    public async Task ADeletedClientsNotes_LeaveAtOnce_ComeBackWithACancel_AndAreGoneAfterTheGracePeriod(bool hasLogin)
    {
        Seeded s = await SeedAsync(hasLogin ? Guid.NewGuid() : null);
        Guid deletedBefore = await AddDeletedNoteAsync(s, DateTime.UtcNow.AddDays(-3));

        await EraseAsync(s);
        (await StoredAsync(s.Note))!.DeletedAt.Should().NotBeNull();

        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
            await new CancelDataErasureHandler(db, NoOpIdentity).Handle(new CancelDataErasureCommand(s.Client), default);
        (await StoredAsync(s.Note))!.DeletedAt.Should().BeNull();
        (await StoredAsync(deletedBefore))!.DeletedAt.Should().NotBeNull("the team had deleted that one");

        await EraseAsync(s);
        ListLogger<RetentionPurgeJob> logger = new();
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(29), logger);
        (await StoredAsync(s.Note)).Should().NotBeNull("the grace period isn't over");
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31), logger);

        (await StoredAsync(s.Note)).Should().BeNull();
        (await StoredAsync(deletedBefore)).Should().BeNull();
        logger.Messages(LogLevel.Information).Should().Contain(m => m.Contains("team notes: hard-purged ")).And.NotContain(m => m.Contains(Marker));
    }

    [Fact]
    public async Task ANoteSavedInTheSameMomentAsTheRequest_DoesNotOutliveTheClientsData()
    {
        Seeded s = await SeedAsync(login: null);
        await EraseAsync(s);
        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
        {
            db.ClientNotes.Add(Note(s.Studio, s.Client));
            await db.SaveChangesAsync();
        }

        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31));

        await using AppDbContext after = fixture.CreateDbContext(s.Studio);
        (await after.ClientNotes.IgnoreQueryFilters().AnyAsync(n => n.ClientId == s.Client)).Should().BeFalse();
    }

    [Fact]
    public async Task NothingAClientOrAnOutsideProgramCanAskFor_HasANote()
    {
        Guid login = Guid.NewGuid();
        Seeded s = await SeedAsync(login);
        ICurrentUser client = User(login, "client");
        IR2Service storage = FakeStorage.Create();
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(s.Studio);

        ClientDataExportResponse export = await new ExportMyDataHandler(db, client, storage, NoOpIdentity, TwoStepOff.Create()).Handle(new ExportMyDataQuery(), default);
        object?[] answers =
        [
            export,
            await new GetMyClientHandler(db, client).Handle(new GetMyClientQuery(), default),
            await new GetMyClientProfileHandler(db, client).Handle(new GetMyClientProfileQuery(), default),
            await new GetPortableProfileHandler(new PortableProfileService(db, storage)).Handle(new GetPortableProfileQuery(login), default),
            await new GetExternalClientsHandler(db).Handle(new GetExternalClientsQuery(), default),
            await new ExportClientsCsvHandler(db, tenant).Handle(new ExportClientsCsvQuery(), default),
        ];

        answers.Should().NotContainNulls("each of them was really asked");
        JsonSerializer.Serialize(answers).Should().NotContain(Marker);
        export.Note.Should().Contain("Notes your studio's team wrote about you are not in this file.");
    }

    // The test above asks what exists today. This one is for what somebody writes tomorrow: a new place that reads notes
    // must be added here, and so be thought about.
    [Fact]
    public void OnlyTheseFiles_ReadTeamNotes()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Pena_e_Arte.Application", "Pena_e_Arte.Application.csproj"))) root = Directory.GetParent(root)!.FullName;

        // Written as db.ClientNotes everywhere; a design review has a ClientNotes field of its own, which is something else.
        string[] readers = [.. new[] { "Pena_e_Arte.Application", "Pena_e_Arte.Infrastructure", "Pena_e_Arte.API" }
            .SelectMany(p => Directory.EnumerateFiles(Path.Combine(root, p), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\b_?(db|context|dbContext)\.ClientNotes\b|\bSet<ClientNote>"))
            .Select(f => Path.GetFileName(f)!)
            .Order(StringComparer.Ordinal)];

        readers.Should().Equal(
            "AddClientNoteCommand.cs", "AppDbContext.cs", "CancelDataErasureCommand.cs", "ClientNoteAccess.cs",
            "GetClientNotesQuery.cs", "RequestDataErasureCommand.cs", "RetentionPurgeJob.cs");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed record Seeded(Guid Studio, Guid Client, Guid Note);

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private static ClientNote Note(Guid studio, Guid client, DateTime? deletedAt = null) =>
        new() { StudioId = studio, ClientId = client, AuthorUserId = Guid.NewGuid(), AuthorRole = "owner", Body = Marker, DeletedAt = deletedAt };

    private static Task<List<ClientNoteResponse>> ListAsync(AppDbContext db, Guid client) =>
        new GetClientNotesHandler(db, User(Guid.NewGuid(), "owner"), NoOpIdentity).Handle(new GetClientNotesQuery(client, null), default);

    private async Task<Seeded> SeedAsync(Guid? login)
    {
        Studio studio = new() { Name = "Demo", Slug = $"demo-{Guid.NewGuid():N}", Currency = "ALL" };
        Client client = new() { StudioId = studio.Id, UserId = login, FirstName = "Ana", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        ClientNote note = Note(studio.Id, client.Id);
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        ClientProfile profile = new() { StudioId = studio.Id, ClientId = client.Id };
        profile.OptInToCrossTenant();
        db.AddRange(studio, client, note, profile);
        await db.SaveChangesAsync();
        return new Seeded(studio.Id, client.Id, note.Id);
    }

    private async Task<Guid> AddDeletedNoteAsync(Seeded s, DateTime deletedAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        ClientNote note = Note(s.Studio, s.Client, deletedAt);
        db.ClientNotes.Add(note);
        await db.SaveChangesAsync();
        return note.Id;
    }

    private async Task<ClientNote?> StoredAsync(Guid note)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        return await db.ClientNotes.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(n => n.Id == note);
    }

    private async Task EraseAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        await new RequestDataErasureHandler(db, NoOpIdentity, FakeStorage.Create(), NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(s.Client), default);
    }

    private async Task RunJobAsync(DateTimeOffset now, ILogger<RetentionPurgeJob>? logger = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionOptions opts = new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = 30 };
        await new RetentionPurgeJob(db, FakeStorage.Create(), NoOpIdentity, Options.Create(opts),
            logger ?? NullLogger<RetentionPurgeJob>.Instance, new TestClock(now)).RunAsync();
    }
}
