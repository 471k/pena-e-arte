using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.ConsentForms.Queries;
using Pena_e_Arte.Application.IntakeForms.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

/// <summary>
/// RUN13 (Phi, 16 Dec 2026, D4-D6): an artist sees intake forms, consent forms and the health profile of their own
/// clients only: assigned to them, or with any appointment with them. Owners and admins see all; 404 never 403.
/// The tenant boundary needs the real filters: ArtistOwnClientsIntegrationTests.
/// </summary>
public class ArtistClientAccessTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly IR2Service _r2 = FakeStorage.Create();

    // ── the helper ───────────────────────────────────────────────────────

    [Fact]
    public async Task AssignedArtist_CanSee()
    {
        (FakeCurrentUser me, Artist artist) = await SeedArtistAsync();
        Client client = await SeedClientAsync(assignedTo: artist.Id);

        (await ArtistClientAccess.CanSeeAsync(_db, me, client.Id, default)).Should().BeTrue();
    }

    [Theory]
    [InlineData(-30, AppointmentStatus.Completed)]
    [InlineData(10, AppointmentStatus.Confirmed)]
    [InlineData(5, AppointmentStatus.Cancelled)]
    [InlineData(1, AppointmentStatus.Pending)]
    public async Task ArtistWithAnyAppointment_PastFutureOrCancelled_CanSee(int days, AppointmentStatus status)
    {
        (FakeCurrentUser me, Artist artist) = await SeedArtistAsync();
        Client client = await SeedClientAsync(assignedTo: null);
        await SeedAppointmentAsync(client.Id, artist.Id, days, status);

        (await ArtistClientAccess.CanSeeAsync(_db, me, client.Id, default)).Should().BeTrue();
    }

    [Fact]
    public async Task OtherArtist_CannotSee()
    {
        (FakeCurrentUser me, _) = await SeedArtistAsync();
        (_, Artist other) = await SeedArtistAsync();
        Client client = await SeedClientAsync(assignedTo: other.Id);
        await SeedAppointmentAsync(client.Id, other.Id, 3, AppointmentStatus.Confirmed);

        (await ArtistClientAccess.CanSeeAsync(_db, me, client.Id, default)).Should().BeFalse();
    }

    [Fact]
    public async Task ArtistLoginWithNoArtistRow_SeesNobody()
    {
        (_, Artist other) = await SeedArtistAsync();
        Client client = await SeedClientAsync(assignedTo: other.Id);

        (await ArtistClientAccess.CanSeeAsync(_db, FakeCurrentUser.Artist(), client.Id, default)).Should().BeFalse();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task OwnerAndAdmin_SeeEveryClient(string role)
    {
        (_, Artist other) = await SeedArtistAsync();
        Client client = await SeedClientAsync(assignedTo: other.Id);

        (await ArtistClientAccess.CanSeeAsync(_db, new FakeCurrentUser(Guid.NewGuid(), role), client.Id, default))
            .Should().BeTrue();
    }

    // ── the handlers ─────────────────────────────────────────────────────

    [Fact]
    public async Task IntakeForms_List_ArtistSeesOwnClientsOnly_WithAndWithoutFilters_OwnerSeesAll()
    {
        Scenario s = await SeedTwoArtistsAsync();
        IntakeForm mine = await SeedIntakeAsync(s.MyClient.Id, s.MyAppointmentId);
        IntakeForm theirs = await SeedIntakeAsync(s.TheirClient.Id, s.TheirAppointmentId);

        List<IntakeFormResponse> all = await new GetIntakeFormsHandler(_db, s.Me, _r2).Handle(new GetIntakeFormsQuery(null, null), default);
        List<IntakeFormResponse> byClient = await new GetIntakeFormsHandler(_db, s.Me, _r2).Handle(new GetIntakeFormsQuery(s.TheirClient.Id, null), default);
        List<IntakeFormResponse> byAppointment = await new GetIntakeFormsHandler(_db, s.Me, _r2).Handle(new GetIntakeFormsQuery(null, s.TheirAppointmentId), default);
        List<IntakeFormResponse> owner = await new GetIntakeFormsHandler(_db, FakeCurrentUser.Owner(), _r2).Handle(new GetIntakeFormsQuery(null, null), default);

        all.Select(f => f.Id).Should().Equal(mine.Id);
        all[0].FileUrl.Should().StartWith("https://signed.test/");
        byClient.Should().BeEmpty();
        byAppointment.Should().BeEmpty();
        owner.Select(f => f.Id).Should().BeEquivalentTo([mine.Id, theirs.Id]);
    }

    [Fact]
    public async Task IntakeForm_Detail_OwnClientWithLink_OtherClient404_OwnerSeesIt()
    {
        Scenario s = await SeedTwoArtistsAsync();
        IntakeForm mine = await SeedIntakeAsync(s.MyClient.Id, s.MyAppointmentId);
        IntakeForm theirs = await SeedIntakeAsync(s.TheirClient.Id, s.TheirAppointmentId);
        _r2.ClearReceivedCalls();

        IntakeFormResponse own = await new GetIntakeFormByIdHandler(_db, s.Me, _r2).Handle(new GetIntakeFormByIdQuery(mine.Id), default);
        _r2.ClearReceivedCalls();
        Func<Task> other = () => new GetIntakeFormByIdHandler(_db, s.Me, _r2).Handle(new GetIntakeFormByIdQuery(theirs.Id), default);

        own.FileUrl.Should().StartWith("https://signed.test/");
        await other.Should().ThrowAsync<NotFoundException>();
        _r2.DidNotReceive().GetReadUrl(Arg.Any<string>(), Arg.Any<TimeSpan?>());
        (await new GetIntakeFormByIdHandler(_db, FakeCurrentUser.Owner(), _r2).Handle(new GetIntakeFormByIdQuery(theirs.Id), default))
            .Id.Should().Be(theirs.Id);
    }

    [Fact]
    public async Task ConsentForms_List_ArtistSeesOwnClientsOnly_OwnerSeesAll()
    {
        Scenario s = await SeedTwoArtistsAsync();
        ConsentForm mine = await SeedConsentAsync(s.MyClient, s.MyAppointmentId);
        ConsentForm theirs = await SeedConsentAsync(s.TheirClient, s.TheirAppointmentId);

        List<ConsentFormResponse> list = await new GetConsentFormsHandler(_db, s.Me, _r2).Handle(new GetConsentFormsQuery(null, null), default);
        List<ConsentFormResponse> byClient = await new GetConsentFormsHandler(_db, s.Me, _r2).Handle(new GetConsentFormsQuery(s.TheirClient.Id, null), default);
        List<ConsentFormResponse> owner = await new GetConsentFormsHandler(_db, FakeCurrentUser.Owner(), _r2).Handle(new GetConsentFormsQuery(null, null), default);

        list.Select(f => f.Id).Should().Equal(mine.Id);
        list[0].FileUrl.Should().StartWith("https://signed.test/");
        byClient.Should().BeEmpty();
        owner.Select(f => f.Id).Should().BeEquivalentTo([mine.Id, theirs.Id]);
    }

    [Fact]
    public async Task ConsentForm_Detail_OwnClientWithLink_OtherClient404_OwnerSeesIt()
    {
        Scenario s = await SeedTwoArtistsAsync();
        ConsentForm mine = await SeedConsentAsync(s.MyClient, s.MyAppointmentId);
        ConsentForm theirs = await SeedConsentAsync(s.TheirClient, s.TheirAppointmentId);
        GetConsentFormByIdHandler Sut(ICurrentUser user) => new(_db, user, _r2, NullLogger<GetConsentFormByIdHandler>.Instance);

        ConsentFormDetailResponse own = await Sut(s.Me).Handle(new GetConsentFormByIdQuery(mine.Id), default);
        _r2.ClearReceivedCalls();
        Func<Task> other = () => Sut(s.Me).Handle(new GetConsentFormByIdQuery(theirs.Id), default);

        own.FileUrl.Should().StartWith("https://signed.test/");
        await other.Should().ThrowAsync<NotFoundException>();
        _r2.DidNotReceive().GetReadUrl(Arg.Any<string>(), Arg.Any<TimeSpan?>());
        (await Sut(FakeCurrentUser.Owner()).Handle(new GetConsentFormByIdQuery(theirs.Id), default)).Id.Should().Be(theirs.Id);
    }

    [Fact]
    public async Task Profile_Read_OwnClient_OtherClient404_OwnerSeesIt()
    {
        Scenario s = await SeedTwoArtistsAsync();
        await SeedProfileAsync(s.MyClient.Id);
        await SeedProfileAsync(s.TheirClient.Id);

        ClientProfileResponse? own = await new GetClientProfileHandler(_db, s.Me).Handle(new GetClientProfileQuery(s.MyClient.Id), default);
        Func<Task> other = () => new GetClientProfileHandler(_db, s.Me).Handle(new GetClientProfileQuery(s.TheirClient.Id), default);
        ClientProfileResponse? owner = await new GetClientProfileHandler(_db, FakeCurrentUser.Owner()).Handle(new GetClientProfileQuery(s.TheirClient.Id), default);

        own!.Allergies.Should().Be("latex");
        await other.Should().ThrowAsync<NotFoundException>();
        owner!.Allergies.Should().Be("latex");
    }

    [Fact]
    public async Task Profile_Write_OtherClient404_AndNothingChanges_OwnClientSaves()
    {
        Scenario s = await SeedTwoArtistsAsync();
        await SeedProfileAsync(s.TheirClient.Id);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studioId);
        UpsertClientProfileRequest request = new(null, "changed", "changed");

        Func<Task> upsertOther = () => new UpsertClientProfileHandler(_db, tenant, s.Me).Handle(new UpsertClientProfileCommand(s.TheirClient.Id, request), default);
        Func<Task> bodyMapOther = () => new UpdateBodyMapHandler(_db, s.Me).Handle(new UpdateBodyMapCommand(s.TheirClient.Id, new UpdateBodyMapRequest(["left-arm"])), default);
        ClientProfileResponse own = await new UpsertClientProfileHandler(_db, tenant, s.Me).Handle(new UpsertClientProfileCommand(s.MyClient.Id, request), default);

        await upsertOther.Should().ThrowAsync<NotFoundException>();
        await bodyMapOther.Should().ThrowAsync<NotFoundException>();
        ClientProfile theirs = _db.ClientProfiles.Single(p => p.ClientId == s.TheirClient.Id);
        theirs.Allergies.Should().Be("latex");
        theirs.BodyMap.Locations.Should().BeEmpty();
        own.Allergies.Should().Be("changed");
    }

    // ── seed ─────────────────────────────────────────────────────────────

    private sealed record Scenario(FakeCurrentUser Me, Client MyClient, Guid MyAppointmentId, Client TheirClient, Guid TheirAppointmentId);

    /// <summary>Two artists in one studio: my client is assigned to me, theirs only has an appointment with them.</summary>
    private async Task<Scenario> SeedTwoArtistsAsync()
    {
        (FakeCurrentUser me, Artist myArtist) = await SeedArtistAsync();
        (_, Artist theirArtist) = await SeedArtistAsync();
        Client mine = await SeedClientAsync(assignedTo: myArtist.Id);
        Client theirs = await SeedClientAsync(assignedTo: null);
        Guid myAppointment = await SeedAppointmentAsync(mine.Id, myArtist.Id, 2, AppointmentStatus.Confirmed);
        Guid theirAppointment = await SeedAppointmentAsync(theirs.Id, theirArtist.Id, 2, AppointmentStatus.Confirmed);
        return new Scenario(me, mine, myAppointment, theirs, theirAppointment);
    }

    private async Task<(FakeCurrentUser User, Artist Artist)> SeedArtistAsync()
    {
        FakeCurrentUser user = FakeCurrentUser.Artist();
        Artist artist = new() { StudioId = _studioId, UserId = user.UserId, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        return (user, artist);
    }

    private async Task<Client> SeedClientAsync(Guid? assignedTo)
    {
        Client client = new() { StudioId = _studioId, ArtistId = assignedTo, FirstName = "Run", LastName = "Thirteen", Email = $"{Guid.NewGuid()}@test.com" };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        return client;
    }

    private async Task<Guid> SeedAppointmentAsync(Guid clientId, Guid artistId, int days, AppointmentStatus status)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            ArtistId = artistId,
            Status = status,
            Date = DateTime.UtcNow.AddDays(days),
            EndDate = DateTime.UtcNow.AddDays(days).AddHours(2),
            DurationMinutes = 120,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        return appointment.Id;
    }

    private async Task<IntakeForm> SeedIntakeAsync(Guid clientId, Guid appointmentId)
    {
        IntakeForm form = new()
        {
            StudioId = _studioId,
            ClientId = clientId,
            AppointmentId = appointmentId,
            FormData = "{}",
            SubmittedAt = DateTime.UtcNow,
            FileUrl = FakeStorage.PrivateRef($"{_studioId}/intake/{Guid.NewGuid()}.pdf"),
        };
        _db.IntakeForms.Add(form);
        await _db.SaveChangesAsync();
        return form;
    }

    private async Task<ConsentForm> SeedConsentAsync(Client client, Guid appointmentId)
    {
        ConsentForm form = new()
        {
            StudioId = _studioId,
            ClientId = client.Id,
            AppointmentId = appointmentId,
            SignatureData = "sig",
            SignedAt = DateTime.UtcNow,
            FileUrl = FakeStorage.PrivateRef($"consent/{_studioId}/{Guid.NewGuid()}.pdf"),
        };
        _db.ConsentForms.Add(form);
        await _db.SaveChangesAsync();
        return form;
    }

    private async Task SeedProfileAsync(Guid clientId)
    {
        _db.ClientProfiles.Add(new ClientProfile { StudioId = _studioId, ClientId = clientId, Allergies = "latex" });
        await _db.SaveChangesAsync();
    }
}
