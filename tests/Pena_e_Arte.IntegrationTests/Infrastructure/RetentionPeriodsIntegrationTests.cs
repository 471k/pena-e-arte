using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// RUN16 (counsel's signed answer 5.12, 16 Dec 2026): intake forms and tattoo records are kept 7 years (2555 days) after
/// the client's last appointment, booking photos 12 months after their appointment, or 30 days after it was cancelled.
/// Against real MySQL. Every date is set off one fixed "now", so the boundaries are exact.
/// </summary>
[Collection("Database")]
public class RetentionPeriodsIntegrationTests(DatabaseFixture fixture)
{
    private static readonly IIdentityService NoOpIdentity = Substitute.For<IIdentityService>();
    private static readonly DateTimeOffset Now = new(DateTime.UtcNow.Date.AddHours(12), TimeSpan.Zero);
    private static DateTime DaysAgo(int days) => Now.UtcDateTime.AddDays(-days);

    // Consent forms and profiles out of the way; the RUN16 periods at their signed defaults.
    private static readonly RetentionOptions Opts = new() { ConsentForms = 100_000, BodyMaps = 100_000 };

    [Fact]
    public void Defaults_AreTheSignedPeriods()
    {
        RetentionOptions defaults = new();
        defaults.IntakeForms.Should().Be(2555);
        defaults.TattooRecords.Should().Be(2555);
        defaults.BookingPhotos.Should().Be(365);
        defaults.CancelledBookingPhotos.Should().Be(30);
        defaults.FileBackups.Should().Be(30);
        // Legal, 24 Dec 2026 (SUPPORT-REQUEST-RETENTION).
        defaults.ErasedClientRequestsToStudio.Should().Be(7);
        defaults.ErasedClientRequestsToUs.Should().Be(25);
        defaults.SupportRequestPictures.Should().Be(365);
    }

    [Fact]
    public async Task IntakeFormsAndTattooRecords_AreKept2555DaysAfterTheLastAppointment_AndGoOnDay2556()
    {
        Guid studio = Guid.NewGuid();
        Client kept = await SeedClientAsync(studio, DaysAgo(2555));
        Client gone = await SeedClientAsync(studio, DaysAgo(2556));
        (Guid keptIntake, Guid keptTattoo) = await AddIntakeAndTattooAsync(studio, kept, DaysAgo(3000));
        (Guid goneIntake, Guid goneTattoo) = await AddIntakeAndTattooAsync(studio, gone, DaysAgo(3000));

        await RunJobAsync();

        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await IntakeDeletedAt(v, keptIntake)).Should().BeNull("the last appointment was 2555 days ago: still inside 7 years");
        (await TattooDeletedAt(v, keptTattoo)).Should().BeNull();
        (await IntakeDeletedAt(v, goneIntake)).Should().Be(Now.UtcDateTime, "the last appointment was 2556 days ago");
        (await TattooDeletedAt(v, goneTattoo)).Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task ANewerAppointment_KeepsOldForms_AndADeletedOneDoesNot()
    {
        Guid studio = Guid.NewGuid();
        Client returning = await SeedClientAsync(studio, DaysAgo(3000), DaysAgo(100));
        Client onlyDeletedSince = await SeedClientAsync(studio, DaysAgo(3000));
        await AddAppointmentAsync(studio, onlyDeletedSince, DaysAgo(100), deletedAt: DaysAgo(50));
        (Guid returningIntake, Guid returningTattoo) = await AddIntakeAndTattooAsync(studio, returning, DaysAgo(3000));
        (Guid deletedIntake, _) = await AddIntakeAndTattooAsync(studio, onlyDeletedSince, DaysAgo(3000));

        await RunJobAsync();

        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await IntakeDeletedAt(v, returningIntake)).Should().BeNull("the client came back 100 days ago");
        (await TattooDeletedAt(v, returningTattoo)).Should().BeNull();
        (await IntakeDeletedAt(v, deletedIntake)).Should().NotBeNull("a deleted appointment is not activity");
    }

    [Fact]
    public async Task ARowNewerThanTheLastAppointment_CountsFromItsOwnDate_AndAClientWithNoAppointmentFromTheRow()
    {
        Guid studio = Guid.NewGuid();
        Client lapsed = await SeedClientAsync(studio, DaysAgo(3000));
        Client neverBooked = await SeedClientAsync(studio);
        (Guid laterIntake, Guid laterTattoo) = await AddIntakeAndTattooAsync(studio, lapsed, DaysAgo(2555));
        (Guid oldIntake, Guid oldTattoo) = await AddIntakeAndTattooAsync(studio, neverBooked, DaysAgo(2556));

        await RunJobAsync();

        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await IntakeDeletedAt(v, laterIntake)).Should().BeNull("filled in 2555 days ago, after the last appointment");
        (await TattooDeletedAt(v, laterTattoo)).Should().BeNull();
        (await IntakeDeletedAt(v, oldIntake)).Should().NotBeNull("no appointment, and its own date is 2556 days ago");
        (await TattooDeletedAt(v, oldTattoo)).Should().NotBeNull();
    }

    [Fact]
    public async Task BookingPhotos_Go12MonthsAfterTheAppointment_Or30DaysAfterACancellation()
    {
        Guid studio = Guid.NewGuid();
        Client client = await SeedClientAsync(studio);
        Guid day365 = await AddPhotoAsync(studio, await AddAppointmentAsync(studio, client, DaysAgo(365), AppointmentStatus.Completed));
        Guid day366 = await AddPhotoAsync(studio, await AddAppointmentAsync(studio, client, DaysAgo(366), AppointmentStatus.Completed));
        Guid noShow200 = await AddPhotoAsync(studio, await AddAppointmentAsync(studio, client, DaysAgo(200), AppointmentStatus.NoShow));
        // Cancelled bookings for a date still ahead: the cancellation date (UpdatedAt) decides.
        Guid cancelled30 = await AddPhotoAsync(studio,
            await AddAppointmentAsync(studio, client, Now.UtcDateTime.AddDays(20), AppointmentStatus.Cancelled, updatedAt: DaysAgo(30)));
        Guid cancelled31 = await AddPhotoAsync(studio,
            await AddAppointmentAsync(studio, client, Now.UtcDateTime.AddDays(20), AppointmentStatus.Cancelled, updatedAt: DaysAgo(31)));

        await RunJobAsync();

        await using AppDbContext v = fixture.CreateDbContext(studio);
        (await PhotoDeletedAt(v, day365)).Should().BeNull("the appointment was 365 days ago");
        (await PhotoDeletedAt(v, day366)).Should().Be(Now.UtcDateTime);
        (await PhotoDeletedAt(v, noShow200)).Should().BeNull("a no-show follows the 12 months");
        (await PhotoDeletedAt(v, cancelled30)).Should().BeNull("cancelled 30 days ago");
        (await PhotoDeletedAt(v, cancelled31)).Should().Be(Now.UtcDateTime, "cancelled 31 days ago, and it never took place");
    }

    [Fact]
    public async Task TheFinishLine_CarriesTheNewCounts()
    {
        ListLogger<RetentionPurgeJob> logger = new();

        await RunJobAsync(logger);

        logger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Contain("booking photos: soft-deleted ")
            .And.Contain("tattoo records: soft-deleted ")
            .And.Contain("intake forms: soft-deleted ");
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private async Task RunJobAsync(ILogger<RetentionPurgeJob>? logger = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionPurgeJob job = new(db, FakeStorage.Create(), NoOpIdentity, Options.Create(Opts),
            logger ?? NullLogger<RetentionPurgeJob>.Instance, new FixedTime(Now));
        await job.RunAsync();
    }

    private static async Task<DateTime?> IntakeDeletedAt(AppDbContext v, Guid id) =>
        (await v.IntakeForms.IgnoreQueryFilters().SingleAsync(i => i.Id == id)).DeletedAt;

    private static async Task<DateTime?> TattooDeletedAt(AppDbContext v, Guid id) =>
        (await v.TattooRecords.IgnoreQueryFilters().SingleAsync(t => t.Id == id)).DeletedAt;

    private static async Task<DateTime?> PhotoDeletedAt(AppDbContext v, Guid id) =>
        (await v.AppointmentAttachments.IgnoreQueryFilters().SingleAsync(p => p.Id == id)).DeletedAt;

    /// <summary>A client with an artist of their own and one Completed appointment on each date given.</summary>
    private async Task<Client> SeedClientAsync(Guid studio, params DateTime[] appointmentDates)
    {
        Artist artist = new() { StudioId = studio, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" };
        Client client = new()
        {
            StudioId = studio,
            FirstName = "Run",
            LastName = "Sixteen",
            Email = $"{Guid.NewGuid()}@test.com",
            Artist = artist,
        };
        await using (AppDbContext ctx = fixture.CreateDbContext(studio))
        {
            ctx.Artists.Add(artist);
            ctx.Clients.Add(client);
            await ctx.SaveChangesAsync();
        }
        foreach (DateTime date in appointmentDates)
            await AddAppointmentAsync(studio, client, date, AppointmentStatus.Completed);
        return client;
    }

    private async Task<Guid> AddAppointmentAsync(Guid studio, Client client, DateTime date,
        AppointmentStatus status = AppointmentStatus.Completed, DateTime? updatedAt = null, DateTime? deletedAt = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studio);
        Appointment appointment = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            ArtistId = client.ArtistId,
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = status,
            UpdatedAt = updatedAt ?? date,
            DeletedAt = deletedAt,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();
        return appointment.Id;
    }

    private async Task<(Guid IntakeId, Guid TattooId)> AddIntakeAndTattooAsync(Guid studio, Client client, DateTime at)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studio);
        IntakeForm intake = new() { StudioId = studio, ClientId = client.Id, FormData = "{}", SubmittedAt = at };
        TattooRecord tattoo = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            ArtistId = client.ArtistId!.Value,
            Description = "RUN16",
            BodyLocation = "arm",
            CompletedAt = at,
        };
        ctx.IntakeForms.Add(intake);
        ctx.TattooRecords.Add(tattoo);
        await ctx.SaveChangesAsync();
        return (intake.Id, tattoo.Id);
    }

    private async Task<Guid> AddPhotoAsync(Guid studio, Guid appointmentId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studio);
        AppointmentAttachment photo = new()
        {
            StudioId = studio,
            AppointmentId = appointmentId,
            ImageUrl = FakeStorage.PrivateRef($"{studio}/pending/{Guid.NewGuid()}.jpg"),
        };
        ctx.AppointmentAttachments.Add(photo);
        await ctx.SaveChangesAsync();
        return photo.Id;
    }
}
