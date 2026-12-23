using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.ConsentForms.Queries;
using Pena_e_Arte.Application.IntakeForms.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// RUN13 (Phi, 16 Dec 2026, D4-D6), against real MySQL so the tenant filter is the real one: two artists in one
/// studio, one client each; each reads their own client's intake form, consent form and profile, and the other's is
/// refused (404 / left out). An artist of another studio sees neither (the tenant filter).
/// </summary>
[Collection("Database")]
public class ArtistOwnClientsIntegrationTests(DatabaseFixture fixture)
{
    private readonly IR2Service _r2 = FakeStorage.Create();

    [Fact]
    public async Task TwoArtistsOneStudio_EachReadsOnlyTheirOwnClientsHealthData_OwnerReadsBoth()
    {
        Guid studio = Guid.NewGuid();
        Side a = await SeedSideAsync(studio, assign: true);   // client assigned to artist A
        Side b = await SeedSideAsync(studio, assign: false);  // client only has a (cancelled) booking with artist B

        await using AppDbContext db = fixture.CreateDbContext(studio);

        foreach ((Side me, Side other) in new[] { (a, b), (b, a) })
        {
            List<IntakeFormResponse> intake = await new GetIntakeFormsHandler(db, me.User, _r2).Handle(new GetIntakeFormsQuery(null, null), default);
            intake.Select(f => f.Id).Should().Equal(me.IntakeId);
            (await new GetIntakeFormsHandler(db, me.User, _r2).Handle(new GetIntakeFormsQuery(other.ClientId, null), default)).Should().BeEmpty();
            (await new GetIntakeFormByIdHandler(db, me.User, _r2).Handle(new GetIntakeFormByIdQuery(me.IntakeId), default))
                .FileUrl.Should().StartWith("https://signed.test/");
            await FluentActions.Awaiting(() => new GetIntakeFormByIdHandler(db, me.User, _r2).Handle(new GetIntakeFormByIdQuery(other.IntakeId), default))
                .Should().ThrowAsync<NotFoundException>();

            List<ConsentFormResponse> consent = await new GetConsentFormsHandler(db, me.User, _r2).Handle(new GetConsentFormsQuery(null, null), default);
            consent.Select(f => f.Id).Should().Equal(me.ConsentId);
            await FluentActions.Awaiting(() => ConsentById(db, me.User).Handle(new GetConsentFormByIdQuery(other.ConsentId), default))
                .Should().ThrowAsync<NotFoundException>();
            (await ConsentById(db, me.User).Handle(new GetConsentFormByIdQuery(me.ConsentId), default))
                .FileUrl.Should().StartWith("https://signed.test/");

            (await new GetClientProfileHandler(db, me.User).Handle(new GetClientProfileQuery(me.ClientId), default))!
                .Allergies.Should().Be("RUN13");
            await FluentActions.Awaiting(() => new GetClientProfileHandler(db, me.User).Handle(new GetClientProfileQuery(other.ClientId), default))
                .Should().ThrowAsync<NotFoundException>();
        }

        StubUser owner = new(Guid.NewGuid(), "owner");
        (await new GetIntakeFormsHandler(db, owner, _r2).Handle(new GetIntakeFormsQuery(null, null), default))
            .Select(f => f.Id).Should().BeEquivalentTo([a.IntakeId, b.IntakeId]);
        (await new GetClientProfileHandler(db, owner).Handle(new GetClientProfileQuery(b.ClientId), default)).Should().NotBeNull();
    }

    [Fact]
    public async Task ArtistOfAnotherStudio_NeverSeesTheClient()
    {
        Guid studioA = Guid.NewGuid();
        Guid studioB = Guid.NewGuid();
        Side a = await SeedSideAsync(studioA, assign: true);
        Side b = await SeedSideAsync(studioB, assign: true);

        // Artist B, working in studio B's tenant, asks for studio A's client: the tenant filter hides the client and
        // its appointments, so the helper answers no, and the handlers 404.
        await using AppDbContext dbB = fixture.CreateDbContext(studioB);
        (await ArtistClientAccess.CanSeeAsync(dbB, b.User, a.ClientId, default)).Should().BeFalse();
        await FluentActions.Awaiting(() => new GetClientProfileHandler(dbB, b.User).Handle(new GetClientProfileQuery(a.ClientId), default))
            .Should().ThrowAsync<NotFoundException>();
        (await new GetIntakeFormsHandler(dbB, b.User, _r2).Handle(new GetIntakeFormsQuery(null, null), default))
            .Select(f => f.Id).Should().Equal(b.IntakeId);
    }

    // ── seed ─────────────────────────────────────────────────────────────

    private sealed record Side(StubUser User, Guid ClientId, Guid IntakeId, Guid ConsentId);

    private sealed record StubUser(Guid UserId, string Role, string? Email = null) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public bool IsImpersonating => false;
        public bool EmailConfirmed => true;
    }

    private GetConsentFormByIdHandler ConsentById(AppDbContext db, ICurrentUser user) =>
        new(db, user, _r2, NullLogger<GetConsentFormByIdHandler>.Instance);

    /// <summary>An artist with a login, a client (assigned to them, or not), one booking between them (cancelled when
    /// not assigned, which must still count), an intake form and a consent form with files, and a profile.</summary>
    private async Task<Side> SeedSideAsync(Guid studio, bool assign)
    {
        StubUser user = new(Guid.NewGuid(), "artist");
        await using AppDbContext ctx = fixture.CreateDbContext(studio);
        Artist artist = new() { StudioId = studio, UserId = user.UserId, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" };
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();
        Client client = new()
        {
            StudioId = studio,
            ArtistId = assign ? artist.Id : null,
            FirstName = "Run",
            LastName = "Thirteen",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        ctx.Clients.Add(client);
        await ctx.SaveChangesAsync();
        Appointment appointment = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            ArtistId = artist.Id,
            Status = assign ? AppointmentStatus.Confirmed : AppointmentStatus.Cancelled,
            Date = DateTime.UtcNow.AddDays(4),
            EndDate = DateTime.UtcNow.AddDays(4).AddHours(2),
            DurationMinutes = 120,
        };
        ctx.Appointments.Add(appointment);
        await ctx.SaveChangesAsync();
        IntakeForm intake = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            FormData = "{}",
            SubmittedAt = DateTime.UtcNow,
            FileUrl = FakeStorage.PrivateRef($"{studio}/intake/{Guid.NewGuid()}.pdf"),
        };
        ConsentForm consent = new()
        {
            StudioId = studio,
            ClientId = client.Id,
            AppointmentId = appointment.Id,
            SignatureData = "sig",
            SignedAt = DateTime.UtcNow,
            FileUrl = FakeStorage.PrivateRef($"consent/{studio}/{Guid.NewGuid()}.pdf"),
        };
        ctx.IntakeForms.Add(intake);
        ctx.ConsentForms.Add(consent);
        ctx.ClientProfiles.Add(new ClientProfile { StudioId = studio, ClientId = client.Id, Allergies = "RUN13" });
        await ctx.SaveChangesAsync();
        return new Side(user, client.Id, intake.Id, consent.Id);
    }
}
