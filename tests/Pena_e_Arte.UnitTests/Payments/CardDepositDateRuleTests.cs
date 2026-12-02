using FluentAssertions;
using MediatR;
using NSubstitute;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Payments;

/// <summary>
/// Rows 2 and 5 of the 55-day note (2 Dec 2026): no new card order more than 50 days before the appointment (the
/// client's deposit and the owner's payment link), with when card payment opens (A5); and the owner's refund refused
/// plainly once POK's 55-day window has passed, without calling POK.
/// </summary>
public class CardDepositDateRuleTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan FiftyDays = TimeSpan.FromDays(50);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _clientUserId = Guid.NewGuid();
    private readonly FixedTimeProvider _clock = new(new DateTimeOffset(Now));

    public CardDepositDateRuleTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _user.UserId.Returns(_clientUserId);
        _user.Role.Returns("client");
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"]));
        _provider.CreatePaymentHoldAsync(Arg.Any<PaymentHoldRequest>(), Arg.Any<CancellationToken>())
            .Returns(("pok-order-new", "pok-order-new"));
        _provider.RefundAsync(default, default!, default, default!, default).ReturnsForAnyArgs("pok-order-1");
        _db.Studios.Add(new Studio { Id = _studioId, Name = "S", Slug = "s", CountryCode = "AL", Currency = "EUR" });
        _db.SaveChanges();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task TheClientsCardDeposit_OpensExactly50DaysBeforeTheStart(int secondsPast, bool opens)
    {
        DateTime start = Now + FiftyDays + TimeSpan.FromSeconds(secondsPast);
        Guid id = await SeedAppointment(start);
        CreateDepositPaymentHandler sut = new(
            _db, _tenant, _user, _provider, Substitute.For<IJobScheduler>(), Substitute.For<IReferenceAmountSnapshotter>(), _clock);

        Func<Task> pay = () => sut.Handle(new CreateDepositPaymentCommand(id), default);

        if (opens)
        {
            await pay.Should().NotThrowAsync();
            await _provider.ReceivedWithAnyArgs(1).CreatePaymentHoldAsync(default!, default);
        }
        else
        {
            (await pay.Should().ThrowAsync<CardPaymentNotYetOpenException>())
                .Which.CardPaymentOpensAtUtc.Should().Be(start - FiftyDays);
            await _provider.DidNotReceiveWithAnyArgs().CreatePaymentHoldAsync(default!, default);
            _db.Payments.Should().BeEmpty("no card order exists until card payment opens");
        }
    }

    [Fact]
    public async Task TheOwnersPaymentLink_FollowsTheSameRule()
    {
        DateTime start = Now + FiftyDays + TimeSpan.FromSeconds(1);
        Guid id = await SeedAppointment(start);
        Guid clientId = _db.Appointments.Single(a => a.Id == id).ClientId;
        CreatePaymentIntentHandler sut = new(
            _db, _tenant, _provider, Substitute.For<IRealtimeNotifier>(), Substitute.For<IReferenceAmountSnapshotter>(), _clock);

        Func<Task> link = () => sut.Handle(new CreatePaymentIntentCommand(new CreatePaymentIntentRequest(id, clientId, 80m)), default);

        (await link.Should().ThrowAsync<CardPaymentNotYetOpenException>())
            .Which.CardPaymentOpensAtUtc.Should().Be(start - FiftyDays);
        await _provider.DidNotReceiveWithAnyArgs().CreatePaymentHoldAsync(default!, default);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public async Task TheOwnersRefund_IsRefusedPlainlyOnceThe55DayWindowHasPassed(int secondsPast, bool refunds)
    {
        Guid id = await SeedAppointment(Now.AddDays(-1));
        DateTime minted = Now - TimeSpan.FromDays(CardRefundWindow.PokRefundWindowDays) - TimeSpan.FromSeconds(secondsPast);
        Payment payment = new()
        {
            StudioId = _studioId,
            AppointmentId = id,
            ClientId = _db.Appointments.Single(a => a.Id == id).ClientId,
            Amount = 80m,
            Currency = "EUR",
            Method = ClientPaymentMethod.Card,
            Status = PaymentStatus.Paid,
            ProviderReferenceId = "pok-order-1",
            HoldExpiresAt = minted.AddMinutes(CardRefundWindow.OrderLifetimeMinutes),
            PaidAt = minted,
        };
        _db.Payments.Add(payment);
        await _db.SaveChangesAsync();
        RefundPaymentHandler sut = new(_db, _provider, Substitute.For<IRealtimeNotifier>(), Substitute.For<ISender>(), _clock);

        Func<Task> refund = () => sut.Handle(new RefundPaymentCommand(payment.Id, null), default);

        if (refunds)
        {
            await refund.Should().NotThrowAsync();
            await _provider.Received(1).RefundAsync(_studioId, "pok-order-1", 80m, "EUR", Arg.Any<CancellationToken>());
        }
        else
        {
            (await refund.Should().ThrowAsync<CardRefundWindowClosedException>())
                .Which.Message.Should().Be(CardRefundWindowClosedException.StaffMessage).And.NotContain("pok-order");
            await _provider.DidNotReceiveWithAnyArgs().RefundAsync(default, default!, default, default!, default);
        }
    }

    private async Task<Guid> SeedAppointment(DateTime start)
    {
        Client client = new() { StudioId = _studioId, UserId = _clientUserId, FirstName = "C", LastName = "L", Email = $"{Guid.NewGuid():N}@c.test" };
        _db.Clients.Add(client);
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = Guid.NewGuid(),
            ClientId = client.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Pending,
            DepositStatus = DepositStatus.Pending,
            DepositAmount = 80m,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }
}
