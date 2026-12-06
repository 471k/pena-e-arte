using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ClearExtensions;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>W4 (R8): over the plan's monthly appointment cap, the owner hears once a UTC month; never throws.</summary>
public class BookingCapNotifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime MonthStart = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();
    private readonly Guid _studioId = Guid.NewGuid();

    public BookingCapNotifierTests() => _settings.BaseUrl.Returns("https://app.example.test");

    private BookingCapNotifier CreateSut(IAppDbContext? db = null) =>
        new(db ?? _db, _notifications, _settings, new FixedTimeProvider(Now), NullLogger<BookingCapNotifier>.Instance);

    private async Task SeedStudio(int? cap, Guid? studioId = null, string ownerEmail = "owner@example.com")
    {
        Guid id = studioId ?? _studioId;
        Plan plan = new() { Id = Guid.NewGuid(), Name = "Free", YearlyDiscountPercent = 0, MaxAppointmentsPerMonth = cap };
        _db.Plans.Add(plan);
        _db.Studios.Add(new Studio { Id = id, Name = "Ink & <Co>", Slug = $"s-{id:N}", OwnerEmail = ownerEmail });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(30),
            GracePeriodEnd = Now.UtcDateTime.AddDays(37),
        });
        await _db.SaveChangesAsync();
    }

    private async Task SeedAppointments(int count, Guid? studioId = null, DateTime? createdAt = null)
    {
        for (int i = 0; i < count; i++)
            _db.Appointments.Add(new Appointment
            {
                StudioId = studioId ?? _studioId,
                ArtistId = Guid.NewGuid(),
                ClientId = Guid.NewGuid(),
                Date = Now.UtcDateTime.AddDays(3),
                EndDate = Now.UtcDateTime.AddDays(3).AddHours(1),
                DurationMinutes = 60,
                Status = AppointmentStatus.Pending,
                DepositStatus = DepositStatus.Pending,
                CreatedAt = createdAt ?? Now.UtcDateTime.AddHours(-1),
            });
        await _db.SaveChangesAsync();
    }

    private Task EmailsSent(int times) => _notifications.Received(times).SendEmailAsync(
        "owner@example.com", BookingCapNotifier.Subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Theory]
    [InlineData(19)]
    [InlineData(20)]
    public async Task UnderOrAtTheCap_NoEmail(int appointments)
    {
        await SeedStudio(20);
        await SeedAppointments(appointments);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task OverTheCap_EmailsTheOwnerOnce_WithTheCountAndTheBillingLink()
    {
        await SeedStudio(20);
        await SeedAppointments(21);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await _notifications.Received(1).SendEmailAsync(
            "owner@example.com", BookingCapNotifier.Subject,
            Arg.Is<string>(b => b.Contains("21 booking requests") && b.Contains("includes 20")
                                && b.Contains("https://app.example.test/billing") && b.Contains("Ink &amp; &lt;Co&gt;")),
            Arg.Any<CancellationToken>());
        NotificationLog log = _db.NotificationLogs.Single();
        log.RecipientType.Should().Be(NotificationRecipientType.Studio);
        log.RecipientId.Should().Be(_studioId);
        log.Channel.Should().Be(NotificationChannel.Email);
        log.Subject.Should().Be(BookingCapNotifier.Subject);
        log.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task ASecondOverCapBooking_SameMonth_SendsNoSecondEmail()
    {
        await SeedStudio(20);
        await SeedAppointments(21);
        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await SeedAppointments(1);
        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await EmailsSent(1);
    }

    [Theory]
    [InlineData(BookingCapNotifier.Subject)]
    [InlineData(BookingCapNotifier.LegacySubject)]
    public async Task ThisMonthsNotice_UnderTheNewOrTheOldSubject_StopsASecondEmail_PrK(string earlierSubject)
    {
        await SeedStudio(20);
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = _studioId,
            RecipientId = _studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = earlierSubject,
            Body = "x",
            IsSuccess = true,
            CreatedAt = MonthStart.AddDays(2),
        });
        await _db.SaveChangesAsync();
        await SeedAppointments(25);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        _db.NotificationLogs.Should().ContainSingle(); // only the earlier notice
    }

    [Theory]
    [InlineData(-3)] // wall clock months behind the injected clock (faketime, a skewed host)
    [InlineData(2)]  // or ahead of it
    public async Task ThisMonthsNotice_IsFoundBySentAt_WhateverTheWallClockCreatedAtSays_ClockSweep(int createdAtMonthOffset)
    {
        await SeedStudio(20);
        // SentAt is the injected clock's month; CreatedAt is TenantEntity's DateTime.UtcNow.
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = _studioId,
            RecipientId = _studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = BookingCapNotifier.Subject,
            Body = "x",
            IsSuccess = true,
            SentAt = MonthStart.AddDays(2),
            CreatedAt = MonthStart.AddMonths(createdAtMonthOffset),
        });
        await _db.SaveChangesAsync();
        await SeedAppointments(25);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task LastMonthsNotice_BySentAt_DoesNotStopThisMonths_EvenWithAThisMonthCreatedAt_ClockSweep()
    {
        await SeedStudio(20);
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = _studioId,
            RecipientId = _studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = BookingCapNotifier.Subject,
            Body = "x",
            IsSuccess = true,
            SentAt = MonthStart.AddSeconds(-1),
            CreatedAt = MonthStart.AddDays(3),
        });
        await _db.SaveChangesAsync();
        await SeedAppointments(21);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await EmailsSent(1);
    }

    [Fact]
    public async Task TheEmail_UsesMarketingsCopy_PrK()
    {
        await SeedStudio(20);
        await SeedAppointments(21);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        BookingCapNotifier.Subject.Should().Be("Your studio is getting more bookings than your plan covers");
        string body = _db.NotificationLogs.Single().Body;
        body.Should().Contain("Your clients are booking more than your plan includes"); // K2 unchanged
        body.Should().Contain("received 21 booking requests this month. Your plan includes 20 a month.");
        body.Should().Contain("Every request came through: clients can still book, and nobody was turned away.");
        body.Should().Contain("Appointments your team adds stop at 20 until next month.");
        body.Should().Contain(">Upgrade your plan</a> for unlimited bookings.");
    }

    [Fact]
    public async Task LastMonthsNotice_DoesNotStopThisMonths()
    {
        await SeedStudio(20);
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = _studioId,
            RecipientId = _studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = BookingCapNotifier.Subject,
            Body = "x",
            IsSuccess = true,
            CreatedAt = MonthStart.AddSeconds(-1),
        });
        await SeedAppointments(30, createdAt: MonthStart.AddDays(-3)); // last month's bookings don't count either
        await SeedAppointments(21);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await EmailsSent(1);
    }

    [Fact]
    public async Task AFailedEmail_IsLogged_AndTheNextOverCapBookingTriesAgain()
    {
        await SeedStudio(20);
        await SeedAppointments(21);
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("provider down"));

        await CreateSut().NotifyIfOverCapAsync(_studioId);
        _db.NotificationLogs.Single().IsSuccess.Should().BeFalse();

        _notifications.ClearSubstitute();
        await CreateSut().NotifyIfOverCapAsync(_studioId);
        await EmailsSent(1);
    }

    [Fact]
    public async Task NoCap_OrNoPlan_NeverEmails()
    {
        await SeedStudio(null);
        await SeedAppointments(500);
        Guid trialStudio = Guid.NewGuid();
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = trialStudio,
            Status = SubscriptionStatus.Trialing,
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(14),
            GracePeriodEnd = Now.UtcDateTime.AddDays(21),
        });
        await _db.SaveChangesAsync();
        await SeedAppointments(500, trialStudio);

        await CreateSut().NotifyIfOverCapAsync(_studioId);
        await CreateSut().NotifyIfOverCapAsync(trialStudio);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task AnotherStudiosBookings_NeverCount_TenantIsolation()
    {
        Guid busyStudio = Guid.NewGuid();
        await SeedStudio(20);
        await SeedStudio(20, busyStudio, ownerEmail: "busy@example.com");
        await SeedAppointments(5);
        await SeedAppointments(40, busyStudio);

        await CreateSut().NotifyIfOverCapAsync(_studioId);

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task AFailure_NeverReachesTheBooking()
    {
        IAppDbContext broken = Substitute.For<IAppDbContext>();
        broken.Subscriptions.Throws(new InvalidOperationException("database down"));

        Func<Task> act = () => CreateSut(broken).NotifyIfOverCapAsync(_studioId);

        await act.Should().NotThrowAsync();
    }
}
