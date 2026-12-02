using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// The slot lists never offer a start the save refuses under the 50-day card-deposit rule (2 Dec 2026): a client's own
/// booking that expects a deposit at a studio that can take card, a guest's the same, and a move of a booking holding a
/// charged card deposit (any caller). Staff lists and cash-only studios are not cut. The limit is returned so the page
/// can say why the calendar stops.
/// </summary>
public class AvailableSlotsCardLimitTests
{
    // Monday 7 June 2027, 10:10 UTC; the limit is Tuesday 27 July 10:10.
    private static readonly DateTimeOffset Now = new(2027, 6, 7, 10, 10, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2027, 6, 7);
    private static readonly DateTime Limit = Now.UtcDateTime.AddDays(CardRefundWindow.CardDepositMaxDaysAhead);
    private static readonly DateOnly LimitDay = Today.AddDays(50);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly FixedTimeProvider _clock = new(Now);
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _artistId = Guid.NewGuid();

    public AvailableSlotsCardLimitTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _user.Role.Returns("client");
        _user.UserId.Returns(Guid.NewGuid());
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"]));
        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "S",
            Slug = "card-studio",
            OwnerEmail = "o@x.test",
            Timezone = "UTC",
            Currency = "EUR",
            IsPublished = true,
            IsActive = true,
            PokMerchantId = "merchant-1",
        });
        _db.StudioCredentialRefs.Add(new StudioCredentialRef { StudioId = _studioId, Provider = CredentialProvider.Pok, SecretPath = "studios/x/pok" });
        _db.Artists.Add(new Artist { Id = _artistId, StudioId = _studioId, FirstName = "A", LastName = "B", Email = "a@b.test" });
        _db.SaveChanges();
        OpenSchedule.Seed(_db, _studioId, _artistId);
    }

    [Fact]
    public async Task AClientsListForABookingWithADeposit_StopsAtTheLimit_AndSaysWhere()
    {
        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, LimitDay, LimitDay, 30, CardDepositExpected: true));

        result.LatestStart.Should().Be(Limit);
        IReadOnlyList<DateTime> starts = result.Days.Single().Starts;
        starts.Should().NotBeEmpty().And.OnlyContain(s => s <= Limit);
        starts.Max().Should().Be(new DateTime(2027, 7, 27, 10, 0, 0, DateTimeKind.Utc), "the last 30-minute start at or before the limit");
    }

    [Fact]
    public async Task ADayEntirelyPastTheLimit_IsEmpty_AndHasNoNextAvailable()
    {
        DateOnly after = LimitDay.AddDays(1);
        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, after, after, 30, CardDepositExpected: true));

        result.Days.Single().Starts.Should().BeEmpty();
        result.NextAvailable.Should().BeNull();
    }

    [Fact]
    public async Task WithoutADepositExpected_TheListIsNotCut()
    {
        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, LimitDay.AddDays(1), LimitDay.AddDays(1), 30));

        result.LatestStart.Should().BeNull();
        result.Days.Single().Starts.Should().NotBeEmpty();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    public async Task AStaffList_IsNotCut(string role)
    {
        _user.Role.Returns(role);
        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, LimitDay.AddDays(1), LimitDay.AddDays(1), 30, CardDepositExpected: true));

        result.LatestStart.Should().BeNull();
        result.Days.Single().Starts.Should().NotBeEmpty();
    }

    [Fact]
    public async Task ACashOnlyStudio_IsNotCut()
    {
        _db.StudioCredentialRefs.RemoveRange(_db.StudioCredentialRefs);
        await _db.SaveChangesAsync();

        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, LimitDay.AddDays(1), LimitDay.AddDays(1), 30, CardDepositExpected: true));

        result.LatestStart.Should().BeNull();
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("client")]
    public async Task AMoveOfABookingWithAChargedCardDeposit_IsCutAt50DaysAfterTheOrder_ForAnyCaller(string role)
    {
        _user.Role.Returns(role);
        Guid clientUserId = _user.UserId;
        Client client = new() { StudioId = _studioId, UserId = clientUserId, FirstName = "C", LastName = "D", Email = "c@d.test" };
        _db.Clients.Add(client);
        DateTime start = Today.AddDays(10).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            ClientId = client.Id,
            Date = start,
            EndDate = start.AddMinutes(30),
            DurationMinutes = 30,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 50m,
        };
        _db.Appointments.Add(appointment);
        DateTime minted = Now.UtcDateTime.AddDays(-5);
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = appointment.Id,
            ClientId = client.Id,
            Amount = 50m,
            Currency = "EUR",
            Method = ClientPaymentMethod.Card,
            Status = PaymentStatus.Paid,
            ProviderReferenceId = "pok-order-1",
            HoldExpiresAt = minted.AddMinutes(CardRefundWindow.OrderLifetimeMinutes),
            PaidAt = minted,
        });
        await _db.SaveChangesAsync();
        DateOnly day = DateOnly.FromDateTime(minted.AddDays(50));

        AvailableSlotsResult result = await Signed(new GetAvailableSlotsQuery(_artistId, day, day, 30, appointment.Id));

        result.LatestStart.Should().Be(minted.AddDays(50));
        result.Days.Single().Starts.Should().OnlyContain(s => s <= minted.AddDays(50));
    }

    [Fact]
    public async Task AGuestsListForABookingWithADeposit_IsCutToo_ReadingTheStudiosCardSetupInItsTenant()
    {
        ICurrentTenant guestTenant = Substitute.For<ICurrentTenant>();
        DateOnly after = LimitDay.AddDays(1);

        AvailableSlotsResult cut = await new GetPublicAvailableSlotsHandler(_db, _clock, guestTenant, _provider)
            .Handle(new GetPublicAvailableSlotsQuery("card-studio", _artistId, after, after, 30, CardDepositExpected: true), default);
        AvailableSlotsResult plain = await new GetPublicAvailableSlotsHandler(_db, _clock, guestTenant, _provider)
            .Handle(new GetPublicAvailableSlotsQuery("card-studio", _artistId, after, after, 30), default);

        cut.LatestStart.Should().Be(Limit);
        cut.Days.Single().Starts.Should().BeEmpty();
        plain.Days.Single().Starts.Should().NotBeEmpty();
        guestTenant.Received().SetTenant(_studioId);
    }

    private Task<AvailableSlotsResult> Signed(GetAvailableSlotsQuery query) =>
        new GetAvailableSlotsHandler(_db, _tenant, _user, _clock, _provider).Handle(query, default);
}
