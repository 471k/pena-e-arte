using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NSubstitute.Extensions;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>SUPPORT-ASSISTANT 17.3 against real MySQL: when a picture from the Help window goes, and that it is in the
/// person's export until then.</summary>
[Collection("Database")]
public class SupportScreenshotsIntegrationTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();

    [Fact]
    public async Task APicture_GoesAfterSevenDays_FileFirst_AndAYoungerOneStays()
    {
        await EmptyAsync();
        IR2Service storage = FakeStorage.CreateHolding(_files);
        SupportScreenshot old = await AddAsync(Guid.NewGuid(), Now.UtcDateTime.AddDays(-7));
        SupportScreenshot young = await AddAsync(null, Now.UtcDateTime.AddDays(-7).AddMinutes(1));
        ListLogger<SupportChatCleanupJob> log = new();

        await CleanUpAsync(storage, log);

        (await IdsAsync()).Should().Equal(young.Id);
        _files.Keys.Should().Equal(KeyOf(young));
        log.Entries.Should().ContainSingle().Which.Message.Should().Contain("1 picture(s) older than 7 days").And.NotContain(KeyOf(old));
    }

    [Fact]
    public async Task AFileThatCantBeDeleted_KeepsItsRow_UntilTheNextRun()
    {
        await EmptyAsync();
        IR2Service storage = FakeStorage.CreateHolding(_files);
        SupportScreenshot stuck = await AddAsync(Guid.NewGuid(), Now.UtcDateTime.AddDays(-8));
        await AddAsync(Guid.NewGuid(), Now.UtcDateTime.AddDays(-8));
        IR2Service broken = FakeStorage.CreateHolding(_files);
        broken.Configure().DeleteAsync(Arg.Any<StorageBucket>(), KeyOf(stuck), Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("The storage is down."));
        ListLogger<SupportChatCleanupJob> log = new();

        await CleanUpAsync(broken, log);
        (await IdsAsync()).Should().Equal(stuck.Id);
        log.Messages(LogLevel.Warning).Should().ContainSingle(m => m.Contains("1 picture(s) could not be deleted"));

        await CleanUpAsync(storage, log);
        (await IdsAsync()).Should().BeEmpty();
        _files.Should().BeEmpty();
    }

    [Fact]
    public async Task AnErasure_TakesThePersonsPicturesAtOnce_AndNobodyElses()
    {
        await EmptyAsync();
        IR2Service storage = FakeStorage.CreateHolding(_files);
        Guid person = Guid.NewGuid(), studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, person);
        await AddAsync(person, DateTime.UtcNow);
        SupportScreenshot theirs = await AddAsync(Guid.NewGuid(), DateTime.UtcNow);
        SupportScreenshot visitors = await AddAsync(null, DateTime.UtcNow);

        await using (AppDbContext db = fixture.CreateDbContext(studio))
        {
            await new RequestDataErasureHandler(db, _identity, storage, NullLogger<RequestDataErasureHandler>.Instance)
                .Handle(new RequestDataErasureCommand(client.Id), default);
        }

        (await IdsAsync()).Should().BeEquivalentTo([theirs.Id, visitors.Id]);
        _files.Keys.Should().BeEquivalentTo(KeyOf(theirs), KeyOf(visitors));
    }

    [Fact]
    public async Task TheFinalPurge_TakesAPictureAddedAfterTheErasure()
    {
        await EmptyAsync();
        IR2Service storage = FakeStorage.CreateHolding(_files);
        Guid person = Guid.NewGuid(), studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, person);
        await using (AppDbContext seed = fixture.CreateDbContext(studio))
        {
            seed.Attach(client);
            client.ErasureRequestedAt = DateTime.UtcNow.AddDays(-60);
            await seed.SaveChangesAsync();
        }
        await AddAsync(person, DateTime.UtcNow);
        SupportScreenshot theirs = await AddAsync(Guid.NewGuid(), DateTime.UtcNow);

        RetentionOptions keep = new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = 30 };
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await new RetentionPurgeJob(db, storage, _identity, Options.Create(keep), NullLogger<RetentionPurgeJob>.Instance, TimeProvider.System).RunAsync();

        (await IdsAsync()).Should().Equal(theirs.Id);
        _files.Keys.Should().Equal(KeyOf(theirs));
    }

    [Fact]
    public async Task TheExport_HasThePersonsPictures_AsSignedLinks()
    {
        await EmptyAsync();
        Guid person = Guid.NewGuid(), studio = Guid.NewGuid();
        await AddClientAsync(studio, person);
        SupportScreenshot mine = await AddAsync(person, Now.UtcDateTime);
        await AddAsync(Guid.NewGuid(), Now.UtcDateTime);
        ICurrentUser me = Substitute.For<ICurrentUser>();
        me.UserId.Returns(person);
        await using AppDbContext db = fixture.CreateDbContext(studio);

        ClientDataExportResponse export = await new ExportMyDataHandler(db, me, FakeStorage.Create(), _identity, TwoStepOff.Create()).Handle(new ExportMyDataQuery(), default);

        ClientDataExportAssistantPicture picture = export.AssistantPictures.Should().ContainSingle().Subject;
        picture.AddedAt.Should().Be(Now.UtcDateTime);
        picture.Url.Should().StartWith(FakeStorage.SignedLink(StorageBucket.Private, KeyOf(mine)));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private async Task CleanUpAsync(IR2Service storage, ILogger<SupportChatCleanupJob> log)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new SupportChatCleanupJob(db, storage, new TestClock(Now), log).RunAsync();
    }

    /// <param name="person">Null for a visitor's.</param>
    private async Task<SupportScreenshot> AddAsync(Guid? person, DateTime at)
    {
        string key = $"support-screenshots/{Guid.NewGuid():N}.webp";
        _files[key] = TestPictures.WebP(100, 80);
        SupportScreenshot row = SupportScreenshot.Create(person, person is null ? new string('b', 64) : null, FakeStorage.PrivateRef(key), at);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.SupportScreenshots.Add(row);
        await db.SaveChangesAsync();
        return row;
    }

    private async Task<Client> AddClientAsync(Guid studio, Guid login)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        Client client = new() { StudioId = studio, UserId = login, FirstName = "Test", LastName = "Client", Email = $"{Guid.NewGuid()}@test.com" };
        db.Studios.Add(new Studio { Id = studio, Name = "Pictures", Slug = studio.ToString("N")[..8], CountryCode = "PT", Currency = "EUR" });
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private async Task EmptyAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.SupportScreenshots.ExecuteDeleteAsync();
    }

    private async Task<List<Guid>> IdsAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.SupportScreenshots.OrderBy(s => s.CreatedAt).Select(s => s.Id).ToListAsync();
    }

    private static string KeyOf(SupportScreenshot screenshot) => screenshot.ImageUrl[(FakeStorage.PrivateUrl.Length + 1)..];
}
