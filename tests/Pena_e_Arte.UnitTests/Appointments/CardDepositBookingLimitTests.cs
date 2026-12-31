using FluentAssertions;
using MediatR;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Infrastructure.Services.BookingDrafts;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Designs.Commands;
using Pena_e_Arte.Application.Public.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// Row 1 and A3 of the 55-day note (2 Dec 2026): a client's or guest's own booking that needs a deposit, at a studio
/// that can take card deposits, can't start more than 50 days ahead. Every self-booking path is limited (client,
/// guest, catalog design request); staff bookings, a studio without card deposits and a booking with no deposit are
/// not. Each caller states who is booking: the shared core can't tell.
/// </summary>
public class CardDepositBookingLimitTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Limit = Now.AddDays(50);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly ISlotLocker _locker = Substitute.For<ISlotLocker>();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(Now));
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _artistId;
    private readonly Guid _clientId;

    public CardDepositBookingLimitTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _locker.TryAcquireLockAsync(default, default, default, default).ReturnsForAnyArgs(true);
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"]));

        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "Ink",
            Slug = "ink-card",
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            IsPublished = true,
            PokMerchantId = "merchant-1",
        });
        _db.StudioCredentialRefs.Add(new StudioCredentialRef { StudioId = _studioId, Provider = CredentialProvider.Pok, SecretPath = "studios/x/pok" });
        Artist artist = new() { StudioId = _studioId, FirstName = "A", LastName = "R", Email = "a@r.test", IsActive = true };
        _db.Artists.Add(artist);
        _artistId = artist.Id;
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Fixed", AmountFixed = 50m, IsActive = true });
        Client client = new() { StudioId = _studioId, UserId = Guid.NewGuid(), FirstName = "C", LastName = "L", Email = "c@l.test" };
        _db.Clients.Add(client);
        _clientId = client.Id;
        _db.SaveChanges();
        OpenSchedule.Seed(_db, _studioId, _artistId);
    }

    // ── Signed-in client ──────────────────────────────────────────────────

    [Fact]
    public async Task AClientsOwnBooking_CanStartExactly50DaysAhead()
    {
        AsClient();
        AppointmentResponse booked = await Book(Limit);
        booked.DepositAmount.Should().Be(50m);
    }

    [Fact]
    public async Task AClientsOwnBooking_OneSecondPast50Days_IsRefused_WithTheLatestStart()
    {
        AsClient();
        (await ((Func<Task>)(() => Book(Limit.AddSeconds(1)))).Should().ThrowAsync<CardDepositDateLimitException>())
            .Which.LatestStartUtc.Should().Be(Limit);
        _db.Appointments.Should().BeEmpty();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    public async Task StaffBookingForAClient_IsNotLimited(string role)
    {
        Guid staffUserId = Guid.NewGuid();
        _db.Artists.Single(a => a.Id == _artistId).UserId = role == "artist" ? staffUserId : null;
        await _db.SaveChangesAsync();
        _user.Role.Returns(role);
        _user.UserId.Returns(staffUserId);
        await ((Func<Task>)(() => Book(Now.AddDays(90)))).Should().NotThrowAsync();
    }

    [Fact]
    public async Task AStudioThatCantTakeCardDeposits_IsNotLimited()
    {
        AsClient();
        _db.StudioCredentialRefs.RemoveRange(_db.StudioCredentialRefs);
        await _db.SaveChangesAsync();

        await ((Func<Task>)(() => Book(Now.AddDays(90)))).Should().NotThrowAsync("with cash only there is no POK refund to protect");
    }

    [Fact]
    public async Task CardPaymentsSwitchedOffPlatformWide_IsNotLimited()
    {
        AsClient();
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"], CardPaymentsEnabled: false));

        await ((Func<Task>)(() => Book(Now.AddDays(90)))).Should().NotThrowAsync();
    }

    [Fact]
    public async Task ABookingWithNoDeposit_IsNotLimited()
    {
        AsClient();
        _db.DepositRules.RemoveRange(_db.DepositRules);
        await _db.SaveChangesAsync();

        AppointmentResponse booked = await Book(Now.AddDays(90));
        booked.DepositAmount.Should().Be(0m);
    }

    // ── Catalog design request ────────────────────────────────────────────

    [Fact]
    public async Task AClientsCatalogDesignRequest_IsLimited_AndStaffsIsNot()
    {
        Design design = new() { StudioId = _studioId, ArtistId = _artistId, ClientId = null, IsCatalogItem = true, Title = "Flash" };
        _db.Designs.Add(design);
        await _db.SaveChangesAsync();
        CreateAppointmentRequest far = new(_artistId, _clientId, Limit.AddSeconds(1), 60, null, "x");

        AsClient();
        await ((Func<Task>)(() => Catalog().Handle(new RequestCatalogDesignCommand(design.Id, far), default)))
            .Should().ThrowAsync<CardDepositDateLimitException>();

        _user.Role.Returns("owner");
        await ((Func<Task>)(() => Catalog().Handle(new RequestCatalogDesignCommand(design.Id, far), default)))
            .Should().NotThrowAsync();
    }

    // ── Guest ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task AGuestBooking_IsLimited_BeforeTheGuestsLoginIsCreated()
    {
        _identity.GetUserIdByEmailAsync(default!, default).ReturnsForAnyArgs((Guid?)null);
        CreateGuestAppointmentRequest req = new(
            "Jamie", "Guest", "jamie@guest.test", "+355690000000", MarketingOptIn: false,
            Booking: new CreateAppointmentRequest(_artistId, Guid.Empty, Limit.AddSeconds(1), 60, null, "A rose"));

        (await ((Func<Task>)(() => Guest().Handle(new CreateGuestAppointmentCommand("ink-card", req), default)))
            .Should().ThrowAsync<CardDepositDateLimitException>()).Which.LatestStartUtc.Should().Be(Limit);

        // No orphaned login: the refusal comes before any write (and the email-collision path is never reached).
        await _identity.DidNotReceiveWithAnyArgs().CreateUserAsync(default!, default!, default!, default, default);
        await _identity.DidNotReceiveWithAnyArgs().GetUserIdByEmailAsync(default!, default);
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private void AsClient()
    {
        Guid userId = _db.Clients.Single(c => c.Id == _clientId).UserId!.Value;
        _user.Role.Returns("client");
        _user.UserId.Returns(userId);
    }

    private Task<AppointmentResponse> Book(DateTime start) =>
        new CreateAppointmentHandler(
                _db, _tenant, _user, _locker, Substitute.For<IJobScheduler>(), Substitute.For<IRealtimeNotifier>(),
                Substitute.For<ISender>(), Substitute.For<IPlanLimitService>(), _provider, _clock, Substitute.For<IBookingCapNotifier>())
            .Handle(new CreateAppointmentCommand(new CreateAppointmentRequest(_artistId, _clientId, start, 60, null, "x")), default);

    private RequestCatalogDesignHandler Catalog() => new(
        _db, _tenant, _user, _locker, Substitute.For<IJobScheduler>(), Substitute.For<IRealtimeNotifier>(),
        Substitute.For<ISender>(), Substitute.For<IPlanLimitService>(), _provider, _clock, Substitute.For<IBookingCapNotifier>());

    private CreateGuestAppointmentHandler Guest() => new(
        _db, _tenant, _identity, _locker, Substitute.For<IJobScheduler>(), Substitute.For<IRealtimeNotifier>(),
        Substitute.For<ISender>(), Substitute.For<IPlanLimitService>(), Substitute.For<IEmailRenderer>(),
        Substitute.For<INotificationService>(), Substitute.For<IAppSettings>(),
        new BookingDraftResumeTokens(new EphemeralDataProtectionProvider()), _clock,
        Substitute.For<ILogger<CreateGuestAppointmentHandler>>(), _provider, Substitute.For<IBookingCapNotifier>(), FakeStorage.Create());
}
