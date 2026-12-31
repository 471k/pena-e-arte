using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// A1 of Desktop's completeness read (2 Dec 2026): the cancellation preview and the cancellation, and the reschedule
/// preview and the reschedule, give the same verdict either side of the card limits, because both sides of each pair
/// call the same CardRefundWindow / RescheduleEligibility function. A6: the refusal is worded for the caller.
/// </summary>
public class CardRefundWindowAgreementTests
{
    // A fixed instant for the cancellation pair; the reschedule pair needs no clock (its limit is anchor + 50 days).
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _artistId = Guid.NewGuid();
    private readonly Guid _clientUserId = Guid.NewGuid();

    public CardRefundWindowAgreementTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _db.Studios.Add(new Studio { Id = _studioId, Name = "S", Slug = _studioId.ToString("N")[..8], CountryCode = "AL", Currency = "EUR" });
        _db.SaveChanges();
        OpenSchedule.Seed(_db, _studioId, _artistId);
    }

    // ── Cancellation: POK's 55-day refund window ───────────────────────────

    [Theory]
    [InlineData("owner", 0)]
    [InlineData("owner", 1)]
    [InlineData("client", 0)]
    [InlineData("client", 1)]
    public async Task TheCancellationPreview_PredictsTheCancellation_AtExactly55DaysAndOneSecondPast(string role, int secondsPast)
    {
        SetRole(role);
        // A week's notice, so a client is refunded in full like staff: the only thing that differs is the payment's age.
        Guid id = await SeedAppointment(Now.AddDays(7));
        DateTime minted = Now - TimeSpan.FromDays(CardRefundWindow.PokRefundWindowDays) - TimeSpan.FromSeconds(secondsPast);
        await SeedChargedCardDeposit(id, minted);
        bool open = secondsPast == 0;

        CancellationPreviewResponse preview = await new GetCancellationPreviewHandler(_db, _user, Clock())
            .Handle(new GetCancellationPreviewQuery(id), default);
        Func<Task> cancel = () => Cancel(id);

        if (open)
        {
            preview.Outcome.Should().Be(nameof(CancellationClientOutcome.FullyRefunded));
            preview.RefundAmount.Should().Be(80m);
            await cancel.Should().NotThrowAsync();
            await _provider.Received(1).RefundAsync(_studioId, "pok-order-1", 80m, "EUR", Arg.Any<CancellationToken>());
            _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Cancelled);
        }
        else
        {
            preview.Outcome.Should().Be(nameof(CancellationClientOutcome.CardRefundWindowClosed));
            preview.RefundAmount.Should().Be(0m, "the cancellation is refused, so nothing moves");
            (await cancel.Should().ThrowAsync<CardRefundWindowClosedException>())
                .Which.Message.Should().Be(role == "client"
                    ? CardRefundWindowClosedException.ClientMessage
                    : CardRefundWindowClosedException.StaffCancelMessage);
            await _provider.DidNotReceiveWithAnyArgs().RefundAsync(default, default!, default, default!, default);
            _db.ChangeTracker.Clear(); // read what was saved, not the handler's tracked copy
            _db.Appointments.Single(a => a.Id == id).Status.Should().Be(AppointmentStatus.Confirmed, "nothing was saved");
        }
    }

    [Theory]
    [InlineData("client", CardRefundWindowClosedException.ClientMessage)]
    [InlineData("owner", CardRefundWindowClosedException.StaffCancelMessage)]
    public async Task WhenPokRefusesForItsAgeLimitAnyway_TheCallerGetsTheirOwnWording(string role, string expected)
    {
        // POK may count from something else than our anchor: its own refusal is mapped to the same exception (with the
        // staff text) by PokAuthClient, and the cancellation rewords it for a client.
        SetRole(role);
        Guid id = await SeedAppointment(Now.AddDays(7));
        await SeedChargedCardDeposit(id, Now.AddDays(-54));
        _provider.RefundAsync(default, default!, default, default!, default)
            .ReturnsForAnyArgs(Task.FromException<string>(new CardRefundWindowClosedException()));

        (await ((Func<Task>)(() => Cancel(id))).Should().ThrowAsync<CardRefundWindowClosedException>())
            .Which.Message.Should().Be(expected).And.NotContain("pok-order");
    }

    [Fact]
    public async Task AnOldHeldDeposit_IsStillReleased_BecauseReleasingIsNotARefund()
    {
        SetRole("owner");
        Guid id = await SeedAppointment(Now.AddDays(7));
        await SeedChargedCardDeposit(id, Now.AddDays(-80), PaymentStatus.Captured);

        CancellationPreviewResponse preview = await new GetCancellationPreviewHandler(_db, _user, Clock())
            .Handle(new GetCancellationPreviewQuery(id), default);
        await Cancel(id);

        preview.Outcome.Should().Be(nameof(CancellationClientOutcome.FullyRefunded));
        await _provider.Received(1).CancelAsync(_studioId, "pok-order-1", Arg.Any<CancellationToken>());
    }

    // ── Reschedule: 50 days after the deposit's order ──────────────────────

    [Theory]
    [InlineData("owner", 0)]
    [InlineData("owner", 1)]
    [InlineData("client", 0)]
    [InlineData("client", 1)]
    public async Task TheReschedulePreview_PredictsTheSave_AtExactly50DaysAndOneSecondPast(string role, int secondsPast)
    {
        SetRole(role);
        // Real clock: the save's notice window reads it. Minted 20 days ago at 10:00 UTC, so the limit falls on a
        // 10:00 start 30 days out, inside the suite's always-open hours whatever time the test runs.
        DateTime minted = DateTime.UtcNow.Date.AddDays(-20).AddHours(10);
        Guid id = await SeedAppointment(DateTime.UtcNow.AddDays(10));
        await SeedChargedCardDeposit(id, minted);
        DateTime limit = minted + TimeSpan.FromDays(CardRefundWindow.CardDepositMaxDaysAhead);

        ReschedulePreviewResponse preview = await new GetReschedulePreviewHandler(_db, _user)
            .Handle(new GetReschedulePreviewQuery(id), default);
        Func<Task> save = () => Reschedule(id, limit.AddSeconds(secondsPast));

        preview.CanReschedule.Should().BeTrue("the appointment itself can move; only the new time is limited");
        preview.LatestNewStart.Should().Be(limit);
        if (secondsPast == 0)
        {
            await save.Should().NotThrowAsync();
        }
        else
        {
            (await save.Should().ThrowAsync<CardDepositDateLimitException>())
                .Which.LatestStartUtc.Should().Be(preview.LatestNewStart!.Value);
        }
    }

    [Fact]
    public async Task ABookingWithoutACardDeposit_HasNoMoveLimit()
    {
        SetRole("owner");
        Guid id = await SeedAppointment(DateTime.UtcNow.AddDays(10));

        ReschedulePreviewResponse preview = await new GetReschedulePreviewHandler(_db, _user)
            .Handle(new GetReschedulePreviewQuery(id), default);

        preview.LatestNewStart.Should().BeNull();
        await ((Func<Task>)(() => Reschedule(id, DateTime.UtcNow.Date.AddDays(120).AddHours(10)))).Should().NotThrowAsync();
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private static FixedTimeProvider Clock() => new(new DateTimeOffset(Now));

    private void SetRole(string role)
    {
        _user.Role.Returns(role);
        _user.UserId.Returns(role == "client" ? _clientUserId : Guid.NewGuid());
    }

    private Task Cancel(Guid id) => new CancelAppointmentHandler(
            _db, _tenant, _user, Substitute.For<IRealtimeNotifier>(), Substitute.For<ISender>(),
            Substitute.For<IJobScheduler>(), _provider, NullLogger<CancelAppointmentHandler>.Instance, Clock())
        .Handle(new CancelAppointmentCommand(id), default);

    private Task Reschedule(Guid id, DateTime newDate) => new RescheduleAppointmentHandler(
            _db, _tenant, _user, Substitute.For<IRealtimeNotifier>(), Substitute.For<ISender>(), Substitute.For<IJobScheduler>(), TimeProvider.System)
        .Handle(new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(newDate, 60, null)), default);

    private async Task<Guid> SeedAppointment(DateTime start)
    {
        Client client = _db.Clients.FirstOrDefault(c => c.UserId == _clientUserId)
            ?? _db.Clients.Add(new Client
            {
                StudioId = _studioId,
                UserId = _clientUserId,
                FirstName = "Cli",
                LastName = "Ent",
                Email = $"{Guid.NewGuid():N}@c.test",
            }).Entity;
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            ClientId = client.Id,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Paid,
            DepositAmount = 80m,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    private async Task SeedChargedCardDeposit(Guid appointmentId, DateTime mintedAt, PaymentStatus status = PaymentStatus.Paid)
    {
        Appointment appointment = _db.Appointments.Single(a => a.Id == appointmentId);
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = appointmentId,
            ClientId = appointment.ClientId,
            Amount = 80m,
            Currency = "EUR",
            Method = ClientPaymentMethod.Card,
            Provider = "pok",
            Status = status,
            ProviderReferenceId = "pok-order-1",
            HoldExpiresAt = mintedAt.AddMinutes(CardRefundWindow.OrderLifetimeMinutes),
            PaidAt = status == PaymentStatus.Paid ? mintedAt.AddDays(3) : null, // a heal: later than the mint (A2)
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
