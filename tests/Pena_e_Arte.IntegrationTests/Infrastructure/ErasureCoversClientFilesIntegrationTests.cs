using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// RUN13 (Phi, 16 Dec 2026, D1-D3): erasure and retention cover intake forms, booking photos (AppointmentAttachment)
/// and tattoo records, files included. Against real MySQL, so the tenant and soft-delete filters are the real ones.
/// </summary>
[Collection("Database")]
public class ErasureCoversClientFilesIntegrationTests(DatabaseFixture fixture)
{
    private static readonly IIdentityService NoOpIdentity = Substitute.For<IIdentityService>();

    private static RetentionOptions Opts(int intakeDays = 2555) =>
        new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = intakeDays, GracePeriodBeforeHardPurge = 30 };

    [Fact]
    public async Task Erasure_SoftDeletesTheThreeKindsInBothStudios_AndCancelRestoresThem()
    {
        Guid userId = Guid.NewGuid();
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        Seeded a = await SeedAsync(studioA, userId);
        Seeded b = await SeedAsync(studioB, userId);
        Seeded bystander = await SeedAsync(studioA, Guid.NewGuid());
        IR2Service r2 = FakeStorage.Create();

        await using (AppDbContext db = fixture.CreateDbContext(studioA))
        {
            RequestDataErasureHandler handler = new(db, NoOpIdentity, r2, NullLogger<RequestDataErasureHandler>.Instance);
            await handler.Handle(new RequestDataErasureCommand(a.ClientId), default);
        }

        await using (AppDbContext verify = fixture.CreateDbContext(studioA))
        {
            foreach (Seeded s in new[] { a, b })
            {
                (await verify.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == s.IntakeId)).DeletedAt.Should().NotBeNull();
                (await verify.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == s.PhotoId)).DeletedAt.Should().NotBeNull();
                (await verify.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == s.TattooId)).DeletedAt.Should().NotBeNull();
            }
            (await verify.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == bystander.IntakeId)).DeletedAt.Should().BeNull();
            (await verify.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == bystander.PhotoId)).DeletedAt.Should().BeNull();
            (await verify.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == bystander.TattooId)).DeletedAt.Should().BeNull();
            // The filter hides them from the studio's ordinary reads at once.
            (await verify.IntakeForms.AnyAsync(i => i.Id == a.IntakeId)).Should().BeFalse();
        }
        await r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using (AppDbContext db = fixture.CreateDbContext(studioB))
        {
            await new CancelDataErasureHandler(db, NoOpIdentity).Handle(new CancelDataErasureCommand(b.ClientId), default);
        }

        await using AppDbContext after = fixture.CreateDbContext(studioA);
        foreach (Seeded s in new[] { a, b })
        {
            (await after.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == s.IntakeId)).DeletedAt.Should().BeNull();
            (await after.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == s.PhotoId)).DeletedAt.Should().BeNull();
            (await after.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == s.TattooId)).DeletedAt.Should().BeNull();
        }
    }

    [Fact]
    public async Task Job_DeletesFilesThenRows_AfterTheGraceWindow_NotBefore()
    {
        Guid studio = Guid.NewGuid();
        Seeded s = await SeedAsync(studio, Guid.NewGuid());
        IR2Service r2 = FakeStorage.Create();

        await SoftDeleteAsync(studio, s, DateTime.UtcNow.AddDays(-20));
        await RunJobAsync(r2, Opts());

        await using (AppDbContext v = fixture.CreateDbContext(studio))
        {
            (await v.IntakeForms.IgnoreQueryFilters().AnyAsync(i => i.Id == s.IntakeId)).Should().BeTrue("20 days is inside the grace window");
            (await v.AppointmentAttachments.IgnoreQueryFilters().AnyAsync(p => p.Id == s.PhotoId)).Should().BeTrue();
            (await v.TattooRecords.IgnoreQueryFilters().AnyAsync(t => t.Id == s.TattooId)).Should().BeTrue();
        }
        foreach (string key in s.Keys)
            await r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), key, Arg.Any<CancellationToken>());

        await SoftDeleteAsync(studio, s, DateTime.UtcNow.AddDays(-40));
        await RunJobAsync(r2, Opts());

        await using (AppDbContext v = fixture.CreateDbContext(studio))
        {
            (await v.IntakeForms.IgnoreQueryFilters().AnyAsync(i => i.Id == s.IntakeId)).Should().BeFalse();
            (await v.AppointmentAttachments.IgnoreQueryFilters().AnyAsync(p => p.Id == s.PhotoId)).Should().BeFalse();
            (await v.TattooRecords.IgnoreQueryFilters().AnyAsync(t => t.Id == s.TattooId)).Should().BeFalse();
        }
        // Every file, the tattoo record's two photos included (private keys route to the private bucket only).
        foreach (string key in s.Keys)
            await r2.Received(1).DeleteAsync(StorageBucket.Private, key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Job_FailingFileDelete_DefersTheRow_AndTheNextRunPurgesIt()
    {
        Guid studio = Guid.NewGuid();
        Seeded s = await SeedAsync(studio, Guid.NewGuid());
        await SoftDeleteAsync(studio, s, DateTime.UtcNow.AddDays(-40));
        string secondTattooPhoto = s.Keys[^1];
        IR2Service failing = FakeStorage.Create();
        failing.DeleteAsync(Arg.Any<StorageBucket>(), secondTattooPhoto, Arg.Any<CancellationToken>())
            .ThrowsAsync(new IOException("storage down"));
        ListLogger<RetentionPurgeJob> logger = new();

        await RunJobAsync(failing, Opts(), logger);

        await using (AppDbContext v = fixture.CreateDbContext(studio))
        {
            (await v.TattooRecords.IgnoreQueryFilters().AnyAsync(t => t.Id == s.TattooId)).Should().BeTrue("one of its files is still there");
            (await v.IntakeForms.IgnoreQueryFilters().AnyAsync(i => i.Id == s.IntakeId)).Should().BeFalse("its own file went");
        }
        logger.Messages(LogLevel.Warning).Should().Contain(m => m.Contains($"tattoo record {s.TattooId}"));
        logger.Messages(LogLevel.Warning).Should().NotContain(m => m.Contains("/"), "a key or address never reaches a log line");

        await RunJobAsync(FakeStorage.Create(), Opts());

        await using AppDbContext after = fixture.CreateDbContext(studio);
        (await after.TattooRecords.IgnoreQueryFilters().AnyAsync(t => t.Id == s.TattooId)).Should().BeFalse("the retry succeeded");
    }

    [Fact]
    public async Task Job_KeepsAFileAnotherLiveRowStillNames()
    {
        Guid studio = Guid.NewGuid();
        Seeded s = await SeedAsync(studio, Guid.NewGuid());
        string sharedKey = s.Keys[0]; // the intake form's file
        await using (AppDbContext db = fixture.CreateDbContext(studio))
        {
            // A live booking photo of the same studio that names the same file.
            Guid appointmentId = (await db.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == s.PhotoId)).AppointmentId;
            db.AppointmentAttachments.Add(new AppointmentAttachment
            {
                StudioId = studio,
                AppointmentId = appointmentId,
                ImageUrl = FakeStorage.PrivateRef(sharedKey),
            });
            await db.SaveChangesAsync();
        }
        await SoftDeleteAsync(studio, s, DateTime.UtcNow.AddDays(-40));
        IR2Service r2 = FakeStorage.Create();

        await RunJobAsync(r2, Opts());

        await r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), sharedKey, Arg.Any<CancellationToken>());
        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await v.IntakeForms.IgnoreQueryFilters().AnyAsync(i => i.Id == s.IntakeId)).Should().BeFalse("the row goes; only the file stays");
    }

    [Fact]
    public async Task Job_IntakeRetention_SoftDeletesAt2555Days_NotAt2554()
    {
        Guid studio = Guid.NewGuid();
        DateTimeOffset now = new(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);
        Seeded old = await SeedAsync(studio, Guid.NewGuid(), submittedAt: now.UtcDateTime.AddDays(-2555).AddMinutes(-1));
        Seeded younger = await SeedAsync(studio, Guid.NewGuid(), submittedAt: now.UtcDateTime.AddDays(-2554).AddMinutes(-1));

        await RunJobAsync(FakeStorage.Create(), Opts(), time: new FixedTime(now));

        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await v.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == old.IntakeId)).DeletedAt.Should().Be(now.UtcDateTime);
        (await v.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == younger.IntakeId)).DeletedAt.Should().BeNull();
        // Retention covers intake forms only (D3): photos and tattoo records get no window in this run.
        (await v.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == old.TattooId)).DeletedAt.Should().BeNull();
        (await v.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == old.PhotoId)).DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task Job_SummaryLine_CarriesTheNewCounts()
    {
        ListLogger<RetentionPurgeJob> logger = new();

        await RunJobAsync(FakeStorage.Create(), Opts(), logger);

        logger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Contain("intake forms: soft-deleted ")
            .And.Contain("booking photos: hard-purged ")
            .And.Contain("tattoo records: hard-purged ")
            .And.Contain("another row still names");
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private sealed record Seeded(Guid ClientId, Guid IntakeId, Guid PhotoId, Guid TattooId, string[] Keys);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private async Task RunJobAsync(IR2Service r2, RetentionOptions opts, ILogger<RetentionPurgeJob>? logger = null,
        TimeProvider? time = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionPurgeJob job = new(db, r2, NoOpIdentity, Options.Create(opts),
            logger ?? NullLogger<RetentionPurgeJob>.Instance, time ?? TimeProvider.System);
        await job.RunAsync();
    }

    private async Task SoftDeleteAsync(Guid studio, Seeded s, DateTime deletedAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        (await db.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == s.IntakeId)).DeletedAt = deletedAt;
        (await db.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == s.PhotoId)).DeletedAt = deletedAt;
        (await db.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == s.TattooId)).DeletedAt = deletedAt;
        await db.SaveChangesAsync();
    }

    /// <summary>A client with an appointment, an intake form, a booking photo and a tattoo record with two photos,
    /// every file private. Keys: intake, booking photo, tattoo photo 1, tattoo photo 2.</summary>
    private async Task<Seeded> SeedAsync(Guid studio, Guid userId, DateTime? submittedAt = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studio);
        Client client = new()
        {
            StudioId = studio,
            UserId = userId,
            FirstName = "Run",
            LastName = "Thirteen",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        Artist artist = new() { StudioId = studio, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" };
        ctx.Clients.Add(client);
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();

        Appointment appointment = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            ArtistId = artist.Id,
            Date = DateTime.UtcNow.AddDays(2),
            EndDate = DateTime.UtcNow.AddDays(2).AddHours(2),
            DurationMinutes = 120,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();

        string[] keys =
        [
            $"{studio}/intake/{Guid.NewGuid()}.pdf",
            $"{studio}/pending/{Guid.NewGuid()}.jpg",
            $"{studio}/tattoos/{Guid.NewGuid()}.jpg",
            $"{studio}/tattoos/{Guid.NewGuid()}.jpg",
        ];
        IntakeForm intake = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            FormData = "{}",
            FileUrl = FakeStorage.PrivateRef(keys[0]),
            SubmittedAt = submittedAt ?? DateTime.UtcNow,
        };
        AppointmentAttachment photo = new()
        {
            StudioId = studio,
            AppointmentId = appointment.Id,
            ImageUrl = FakeStorage.PrivateRef(keys[1]),
        };
        TattooRecord tattoo = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            ArtistId = artist.Id,
            AppointmentId = appointment.Id,
            Description = "RUN13",
            BodyLocation = "arm",
            CompletedAt = DateTime.UtcNow,
            PhotoUrls = [FakeStorage.PrivateRef(keys[2]), FakeStorage.PrivateRef(keys[3])],
        };
        ctx.IntakeForms.Add(intake);
        ctx.AppointmentAttachments.Add(photo);
        ctx.TattooRecords.Add(tattoo);
        await ctx.SaveChangesAsync();
        return new Seeded(client.Id, intake.Id, photo.Id, tattoo.Id, keys);
    }
}
