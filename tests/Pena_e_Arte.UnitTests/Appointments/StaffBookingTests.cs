using FluentAssertions;
using FluentValidation.Results;
using MediatR;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Appointments.Validators;
using Pena_e_Arte.Application.Designs.Commands;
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
/// STAFF-BOOKING (26 Dec 2026): owners and artists book for a client. The client must be one of the studio's, an artist
/// books only for themselves, the appointment is confirmed at once, and the client gets the confirmation. A client's own
/// booking stays a request with the messages it always had. Another studio's client is refused by the tenant's query
/// filter, which this fake database doesn't have: see StaffBookingIntegrationTests.
/// </summary>
public class StaffBookingTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Start = Now.AddDays(5);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ISlotLocker _locker = Substitute.For<ISlotLocker>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly FakeCurrentUser _owner = FakeCurrentUser.Owner();
    private readonly FakeCurrentUser _artistUser = FakeCurrentUser.Artist();
    private readonly Artist _own;
    private readonly Artist _other;
    private readonly Client _client;

    public StaffBookingTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _locker.TryAcquireLockAsync(default, default, default, default).ReturnsForAnyArgs(true);
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"]));

        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "Ink",
            Slug = "ink-staff",
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            PokMerchantId = "merchant-1",
        });
        _db.StudioCredentialRefs.Add(new StudioCredentialRef { StudioId = _studioId, Provider = CredentialProvider.Pok, SecretPath = "studios/x/pok" });
        _own = new Artist { StudioId = _studioId, UserId = _artistUser.UserId, FirstName = "Own", LastName = "Artist", Email = "own@a.test" };
        _other = new Artist { StudioId = _studioId, UserId = Guid.NewGuid(), FirstName = "Other", LastName = "Artist", Email = "other@a.test" };
        _client = new Client { StudioId = _studioId, FirstName = "Cli", LastName = "Ent", Email = "client@c.test" };
        _db.Artists.AddRange(_own, _other);
        _db.Clients.Add(_client);
        _db.SaveChanges();
        OpenSchedule.Seed(_db, _studioId, _own.Id);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            _db.ArtistSchedules.Add(new ArtistSchedule
            {
                StudioId = _studioId,
                ArtistId = _other.Id,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = new TimeSpan(23, 59, 0),
                IsAvailable = true,
            });
        _db.SaveChanges();
    }

    // ── The client ────────────────────────────────────────────────────────

    [Fact]
    public async Task AnUnknownClient_IsNotFound_AndNothingIsWritten()
    {
        await Refused<NotFoundException>(_owner, clientId: Guid.NewGuid());
    }

    [Fact]
    public async Task AnArchivedClient_IsRefused_WithTheWayOut()
    {
        _client.ArchivedAt = Now;
        await _db.SaveChangesAsync();
        (await Refused<BusinessRuleViolationException>(_owner)).Message.Should().Be("This client is archived. Restore them first.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // restoring wouldn't help, so this is the reason that counts
    public async Task AClientWhoseDataIsBeingDeleted_IsRefused(bool alsoArchived)
    {
        _client.ErasureRequestedAt = Now;
        _client.ArchivedAt = alsoArchived ? Now : null;
        await _db.SaveChangesAsync();
        (await Refused<BusinessRuleViolationException>(_owner)).Message.Should().Be("This client's data is being deleted.");
    }

    [Fact]
    public async Task TheFlashDesignRoute_HasTheSameRules()
    {
        Design flash = new() { StudioId = _studioId, ArtistId = _other.Id, IsCatalogItem = true, Title = "Flash" };
        _db.Designs.Add(flash);
        await _db.SaveChangesAsync();

        Func<Task> unknown = () => Flash(_owner, flash.Id, Request() with { ClientId = Guid.NewGuid() });
        await unknown.Should().ThrowAsync<NotFoundException>();
        _db.Designs.Should().ContainSingle();

        AppointmentResponse booked = await Flash(_artistUser, flash.Id, Request() with { ArtistId = _other.Id });
        booked.ArtistId.Should().Be(_own.Id);
        booked.Status.Should().Be("Confirmed");
        _db.Designs.Single(d => !d.IsCatalogItem).ArtistId.Should().Be(_own.Id, "whoever tattoos it has the design's thread");
    }

    // ── The artist ────────────────────────────────────────────────────────

    [Fact]
    public async Task AnArtist_BooksOnlyForThemselves_WhateverTheRequestSays()
    {
        (await Book(_artistUser, Request() with { ArtistId = _other.Id })).ArtistId.Should().Be(_own.Id);
        (await Book(_artistUser, Request(Start.AddHours(3)) with { ArtistId = null })).ArtistId.Should().Be(_own.Id);
    }

    [Fact]
    public async Task AnArtistWithoutAProfile_IsForbidden() => await Refused<ForbiddenException>(FakeCurrentUser.Artist());

    [Fact]
    public async Task AnInactiveArtist_CannotBeBooked()
    {
        _other.IsActive = false;
        await _db.SaveChangesAsync();
        (await Refused<BusinessRuleViolationException>(_owner)).Message.Should().Be("This artist isn't active. Choose another one.");
    }

    // ── Confirmed at once ─────────────────────────────────────────────────

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    public async Task StaffBookings_AreConfirmed_AndTheClientGetsTheConfirmation(string role)
    {
        AppointmentResponse booked = await Book(role == "owner" ? _owner : _artistUser, Request());

        booked.Status.Should().Be("Confirmed");
        _db.Appointments.Single().Status.Should().Be(AppointmentStatus.Confirmed);
        await _sender.Received(1).Send(new SendAppointmentConfirmationCommand(booked.Id), Arg.Any<CancellationToken>());
        await _sender.Received(1).Send(new SendStaffBookingNotificationCommand(booked.Id), Arg.Any<CancellationToken>());
        _sender.ReceivedCalls().Should().HaveCount(2, "no \"Booking request received\"");
        _jobs.Received(1).EnqueueWebhookDelivery(_studioId, "appointment.created", booked.Id);
        await _realtime.Received(1).NotifyStudioAsync(
            _studioId, "AppointmentCreated", Arg.Is<AppointmentResponse>(r => r.Status == "Confirmed"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutAnArtist_ItStaysARequest_AsBefore()
    {
        AppointmentResponse booked = await Book(_owner, Request() with { ArtistId = null });

        booked.Status.Should().Be("Pending");
        await _sender.Received(1).Send(new SendAppointmentCreatedNotificationCommand(booked.Id), Arg.Any<CancellationToken>());
        _sender.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task AClientsOwnBooking_StaysARequest_WithTheMessageItAlwaysHad()
    {
        FakeCurrentUser client = FakeCurrentUser.Client();
        _client.UserId = client.UserId;
        await _db.SaveChangesAsync();

        AppointmentResponse booked = await Book(client, Request() with { ArtistId = _other.Id });

        booked.Status.Should().Be("Pending");
        booked.ArtistId.Should().Be(_other.Id, "a client chooses any artist");
        await _sender.Received(1).Send(new SendAppointmentCreatedNotificationCommand(booked.Id), Arg.Any<CancellationToken>());
        _sender.ReceivedCalls().Should().ContainSingle();
    }

    // ── The deposit's sentence ────────────────────────────────────────────

    [Theory]
    [InlineData(true, true, 5, 50, StaffBookingDeposit.InMyBookingsOrCash)]
    [InlineData(false, true, 5, 50, StaffBookingDeposit.CashAtTheStudio)] // no account: no My bookings
    [InlineData(true, false, 5, 50, StaffBookingDeposit.CashAtTheStudio)] // the studio takes no cards
    [InlineData(true, true, 51, 50, StaffBookingDeposit.CashAtTheStudio)] // too far ahead for a card today
    [InlineData(true, true, 5, 0, StaffBookingDeposit.None)]
    public async Task TheConfirmation_SaysHowTheDepositCanBePaid(bool hasLogin, bool takesCards, int daysAhead, int deposit, StaffBookingDeposit expected)
    {
        _client.UserId = hasLogin ? Guid.NewGuid() : null;
        if (!takesCards) _db.StudioCredentialRefs.RemoveRange(_db.StudioCredentialRefs);
        if (deposit > 0) _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Fixed", AmountFixed = deposit, IsActive = true });
        await _db.SaveChangesAsync();

        AppointmentResponse booked = await Book(_owner, Request(Now.AddDays(daysAhead)));

        booked.DepositAmount.Should().Be(deposit);
        await _sender.Received(1).Send(new SendAppointmentConfirmationCommand(booked.Id, expected), Arg.Any<CancellationToken>());
    }

    // ── The limits that stay ──────────────────────────────────────────────

    [Fact]
    public async Task OverThePlansLimit_NothingIsWrittenOrSent()
    {
        _planLimits.EnsureWithinLimitAsync(QuotaType.AppointmentsPerMonth, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PlanLimitExceededException("limit"));
        await Refused<PlanLimitExceededException>(_owner);
    }

    /// <summary>The answer to the first was lost on its way, so staff press the button again.</summary>
    [Fact]
    public async Task TheSameBookingAgain_IsTheOneThatIsThere_AndNothingIsSentTwice()
    {
        AppointmentResponse first = await Book(_owner, Request());
        _sender.ClearReceivedCalls();
        _jobs.ClearReceivedCalls();

        AppointmentResponse again = await Book(_owner, Request());

        again.Id.Should().Be(first.Id);
        again.Status.Should().Be("Confirmed");
        _db.Appointments.Should().ContainSingle();
        _sender.ReceivedCalls().Should().BeEmpty();
        _jobs.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AnotherClient_OrAnotherLength_AtThatTime_IsStillTaken()
    {
        await Book(_owner, Request());
        Client someoneElse = new() { StudioId = _studioId, FirstName = "Some", LastName = "One", Email = "someone@c.test" };
        _db.Clients.Add(someoneElse);
        await _db.SaveChangesAsync();

        await ((Func<Task>)(() => Book(_owner, Request() with { ClientId = someoneElse.Id }))).Should().ThrowAsync<SlotAlreadyBookedException>();
        await ((Func<Task>)(() => Book(_owner, Request() with { DurationMinutes = 180 }))).Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    /// <summary>A client who asked for this time themselves has a request: staff confirm that one.</summary>
    [Fact]
    public async Task AClientsOwnRequest_IsNotTakenForAStaffBooking()
    {
        await Book(_owner, Request());
        _db.Appointments.Single().BookedByClient = true;
        await _db.SaveChangesAsync();

        await ((Func<Task>)(() => Book(_owner, Request()))).Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    [Fact]
    public async Task OverAnotherAppointment_OrOutsideTheHours_IsRefused()
    {
        await Book(_owner, Request());
        _sender.ClearReceivedCalls();

        await ((Func<Task>)(() => Book(_owner, Request(Start.AddMinutes(30))))).Should().ThrowAsync<SlotAlreadyBookedException>();
        _db.ArtistTimeOffs.Add(new ArtistTimeOff { StudioId = _studioId, ArtistId = _other.Id, StartDate = Now.Date.AddDays(6), EndDate = Now.Date.AddDays(6) });
        await _db.SaveChangesAsync();
        await ((Func<Task>)(() => Book(_owner, Request(Now.AddDays(6))))).Should().ThrowAsync<BusinessRuleViolationException>();

        _db.Appointments.Should().ContainSingle();
        _sender.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(29, false)]
    [InlineData(32, true)]
    public void LessThanHalfAnHourAhead_IsRefused_ForStaffToo(int minutes, bool allowed)
    {
        ValidationResult result = new CreateAppointmentValidator(FakeStorage.Create(), _tenant)
            .Validate(new CreateAppointmentCommand(Request(DateTime.UtcNow.AddMinutes(minutes))));

        result.IsValid.Should().Be(allowed);
    }

    [Fact]
    public async Task ForTomorrow_OnlyTheReminderAheadIsPlanned_ByTheInjectedClock()
    {
        AppointmentResponse booked = await Book(_owner, Request(Now.AddHours(25)));

        _jobs.Received(1).ScheduleAppointmentReminder(booked.Id, "24h", new DateTimeOffset(Now.AddHours(1)));
        _jobs.DidNotReceive().ScheduleAppointmentReminder(Arg.Any<Guid>(), "48h", Arg.Any<DateTimeOffset>());
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private CreateAppointmentRequest Request(DateTime? start = null) => new(_other.Id, _client.Id, start ?? Start, 60, null, "A rose");

    private Task<AppointmentResponse> Book(ICurrentUser user, CreateAppointmentRequest request) =>
        new CreateAppointmentHandler(_db, _tenant, user, _locker, _jobs, _realtime, _sender, _planLimits, _provider,
                new FixedTimeProvider(new DateTimeOffset(Now)), Substitute.For<IBookingCapNotifier>())
            .Handle(new CreateAppointmentCommand(request), default);

    private Task<AppointmentResponse> Flash(ICurrentUser user, Guid designId, CreateAppointmentRequest request) =>
        new RequestCatalogDesignHandler(_db, _tenant, user, _locker, _jobs, _realtime, _sender, _planLimits, _provider,
                new FixedTimeProvider(new DateTimeOffset(Now)), Substitute.For<IBookingCapNotifier>())
            .Handle(new RequestCatalogDesignCommand(designId, request), default);

    private async Task<TException> Refused<TException>(ICurrentUser user, Guid? clientId = null) where TException : Exception
    {
        Func<Task> act = () => Book(user, Request() with { ClientId = clientId ?? _client.Id });
        TException refusal = (await act.Should().ThrowAsync<TException>()).Which;
        _db.Appointments.Should().BeEmpty();
        _sender.ReceivedCalls().Should().BeEmpty();
        _jobs.ReceivedCalls().Should().BeEmpty();
        return refusal;
    }
}
