using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Reports.OwnerMonthly;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Reports;

/// <summary>W6: the monthly summary's definitions, who is emailed, and what a second run or an admin re-run does.</summary>
public class OwnerMonthlyReportTests
{
    private static readonly DateOnly November = new(2026, 11, 1);
    private const string ClientName = "Zana Kola";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly INotificationPreferenceService _prefs = Substitute.For<INotificationPreferenceService>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();
    private readonly Studio _studio;
    private readonly Guid _clientId = Guid.NewGuid();

    public OwnerMonthlyReportTests()
    {
        _studio = new Studio
        {
            Name = "Ink & Iron",
            Slug = "ink-iron",
            OwnerEmail = "owner@example.test",
            Currency = "EUR",
            Timezone = "Europe/Tirane",
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        };
        _db.Studios.Add(_studio);
        _db.Clients.Add(new Client { Id = _clientId, StudioId = _studio.Id, FirstName = "Zana", LastName = "Kola", Email = "z@example.test" });
        _db.SaveChanges();
        _settings.BaseUrl.Returns("https://app.example.test");
        _prefs.IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<NotificationType>(), Arg.Any<NotificationChannel>(), Arg.Any<CancellationToken>())
            .Returns(true);
    }

    private OwnerMonthlyReportGenerator Generator() => new(
        _db, _tenant, _notifications, _prefs, _settings,
        new FixedTimeProvider(new DateTimeOffset(2026, 12, 1, 7, 0, 0, TimeSpan.Zero)),
        NullLogger<OwnerMonthlyReportGenerator>.Instance);

    private static DateTime Utc(int month, int day, int hour, int minute = 0, int year = 2026) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private Appointment Appointment(DateTime date, DepositStatus deposit = DepositStatus.Paid)
    {
        Appointment a = new()
        {
            StudioId = _studio.Id,
            ClientId = _clientId,
            Date = date,
            EndDate = date.AddHours(1),
            DurationMinutes = 60,
            DepositStatus = deposit,
        };
        _db.Appointments.Add(a);
        return a;
    }

    private void Booking(DateTime createdAtUtc, bool byClient)
    {
        _db.Appointments.Add(new Appointment
        {
            StudioId = _studio.Id,
            ClientId = _clientId,
            Date = Utc(12, 20, 10),
            EndDate = Utc(12, 20, 11),
            DurationMinutes = 60,
            CreatedAt = createdAtUtc,
            BookedByClient = byClient,
        });
    }

    private void Payment(Appointment a, decimal amount, PaymentStatus status, string currency = "EUR", decimal? refunded = null) =>
        _db.Payments.Add(new Payment
        {
            StudioId = _studio.Id,
            AppointmentId = a.Id,
            ClientId = _clientId,
            Amount = amount,
            Status = status,
            Currency = currency,
            PaidAt = a.Date.AddDays(-3),
            RefundedAmount = refunded,
        });

    private void WeekdayHours()
    {
        foreach (DayOfWeek day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
            _db.StudioHours.Add(new StudioHours { StudioId = _studio.Id, DayOfWeek = day, StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(18) });
        _db.StudioHours.Add(new StudioHours
        {
            StudioId = _studio.Id,
            DayOfWeek = DayOfWeek.Saturday,
            StartTime = TimeSpan.FromHours(10),
            EndTime = TimeSpan.FromHours(14),
            IsOpen = false,
        });
    }

    private void Log(NotificationChannel channel, DateTime sentAt, bool success = true, string? kind = NotificationKinds.Reminder) =>
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = _studio.Id,
            RecipientId = _clientId,
            RecipientType = NotificationRecipientType.Client,
            Channel = channel,
            Body = "x",
            SentAt = sentAt,
            IsSuccess = success,
            Kind = kind,
        });

    [Fact]
    public async Task Deposits_kept_counts_forfeited_appointments_of_the_month_and_sums_what_was_kept_in_the_studio_currency()
    {
        Payment(Appointment(Utc(11, 10, 10), DepositStatus.Forfeited), 50m, PaymentStatus.Paid);
        Payment(Appointment(Utc(11, 12, 10), DepositStatus.Forfeited), 50m, PaymentStatus.Refunded, refunded: 20m); // 30 kept
        Payment(Appointment(Utc(11, 14, 10), DepositStatus.Refunded), 50m, PaymentStatus.Refunded, refunded: 50m); // given back: not kept
        Payment(Appointment(Utc(11, 16, 10), DepositStatus.Forfeited), 5000m, PaymentStatus.Paid, currency: "ALL"); // other currency
        Payment(Appointment(Utc(12, 2, 10), DepositStatus.Forfeited), 50m, PaymentStatus.Paid); // December
        await _db.SaveChangesAsync();

        OwnerMonthlyFigures f = await OwnerMonthlyReportCalculator.ComputeAsync(_db, _studio, November, default);

        f.DepositsKeptCount.Should().Be(3);
        f.DepositsKeptAmount.Should().Be(80m);
        f.Currency.Should().Be("EUR");
        f.DepositsOtherCurrencyCount.Should().Be(1);
    }

    [Fact]
    public async Task The_month_is_the_studios_own_an_appointment_at_00_30_Tirane_on_1_November_is_November()
    {
        Appointment(Utc(10, 31, 23, 30), DepositStatus.Forfeited); // 1 Nov 00:30 in Tirane (CET)
        Appointment(Utc(11, 30, 23, 30), DepositStatus.Forfeited); // 1 Dec 00:30 in Tirane
        await _db.SaveChangesAsync();

        OwnerMonthlyFigures f = await OwnerMonthlyReportCalculator.ComputeAsync(_db, _studio, November, default);

        f.DepositsKeptCount.Should().Be(1);
        f.AppointmentsInMonth.Should().Be(1);
    }

    [Fact]
    public async Task Outside_opening_hours_counts_client_bookings_made_while_closed_closed_days_included_staff_bookings_never()
    {
        WeekdayHours();
        Booking(Utc(11, 2, 20, 30), byClient: true);   // Monday 21:30 local: outside
        Booking(Utc(11, 2, 9, 30), byClient: true);    // Monday 10:30 local: open
        Booking(Utc(11, 2, 20, 30), byClient: false);  // staff, Monday 21:30: never counted
        Booking(Utc(11, 8, 11), byClient: true);       // Sunday, no hours: closed day
        Booking(Utc(11, 7, 10), byClient: true);       // Saturday 11:00, entry marked closed
        Booking(Utc(10, 31, 23, 30), byClient: true);  // Sunday 1 Nov 00:30 local: November, closed
        Booking(Utc(11, 30, 23, 30), byClient: true);  // 1 Dec 00:30 local: December
        await _db.SaveChangesAsync();

        OwnerMonthlyFigures f = await OwnerMonthlyReportCalculator.ComputeAsync(_db, _studio, November, default);

        f.AfterHoursBookingsCount.Should().Be(4);
    }

    [Fact]
    public async Task A_studio_with_no_opening_hours_set_reads_zero_after_hours_bookings()
    {
        Booking(Utc(11, 2, 20, 30), byClient: true);
        await _db.SaveChangesAsync();

        OwnerMonthlyFigures f = await OwnerMonthlyReportCalculator.ComputeAsync(_db, _studio, November, default);

        f.AfterHoursBookingsCount.Should().Be(0);
    }

    [Fact]
    public async Task Reminders_sent_counts_successful_reminder_rows_of_the_month_by_channel()
    {
        Log(NotificationChannel.Sms, Utc(11, 3, 9));
        Log(NotificationChannel.Sms, Utc(11, 4, 9));
        Log(NotificationChannel.Email, Utc(11, 4, 9));
        Log(NotificationChannel.Email, Utc(11, 5, 9), success: false); // failed: not sent
        Log(NotificationChannel.Email, Utc(11, 5, 9), kind: null);      // not a reminder
        Log(NotificationChannel.Sms, Utc(12, 1, 9));                    // December
        await _db.SaveChangesAsync();

        OwnerMonthlyFigures f = await OwnerMonthlyReportCalculator.ComputeAsync(_db, _studio, November, default);

        f.RemindersSentSms.Should().Be(2);
        f.RemindersSentEmail.Should().Be(1);
    }

    [Fact]
    public async Task With_activity_the_report_is_stored_and_the_owner_is_emailed_once_without_client_names()
    {
        Payment(Appointment(Utc(11, 10, 10), DepositStatus.Forfeited), 50m, PaymentStatus.Paid);
        await _db.SaveChangesAsync();

        OwnerMonthlyRunResult result = await Generator().RunAsync(November, overwrite: false, default);

        result.Created.Should().Be(1);
        result.Emailed.Should().Be(1);
        OwnerMonthlyReport report = _db.OwnerMonthlyReports.Single();
        report.Month.Should().Be(November);
        report.DepositsKeptCount.Should().Be(1);
        report.EmailedAt.Should().NotBeNull();
        await _notifications.Received(1).SendEmailAsync(
            "owner@example.test",
            "Your TattooOS summary for November 2026",
            Arg.Is<string>(b => b.Contains("Ink &amp; Iron") && b.Contains("50.00 EUR") && !b.Contains("Zana") && !b.Contains("Kola")),
            Arg.Any<CancellationToken>());
        NotificationLog log = _db.NotificationLogs.Single();
        log.RecipientType.Should().Be(NotificationRecipientType.Studio);
        log.Kind.Should().BeNull();
        _tenant.Received().SetTenant(_studio.Id);
    }

    [Fact]
    public async Task With_no_appointment_in_the_month_the_report_is_stored_but_no_email_is_sent()
    {
        OwnerMonthlyRunResult result = await Generator().RunAsync(November, overwrite: false, default);

        result.Created.Should().Be(1);
        result.EmailSkipped.Should().Be(1);
        _db.OwnerMonthlyReports.Single().EmailedAt.Should().BeNull();
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task An_owner_who_turned_the_email_off_still_gets_the_stored_report_but_no_email()
    {
        Appointment(Utc(11, 10, 10));
        await _db.SaveChangesAsync();
        _prefs.IsEnabledAsync(_studio.Id, NotificationType.MonthlySummary, NotificationChannel.Email, Arg.Any<CancellationToken>())
            .Returns(false);

        await Generator().RunAsync(November, overwrite: false, default);

        _db.OwnerMonthlyReports.Should().ContainSingle();
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task A_second_job_run_leaves_the_stored_month_alone_and_sends_no_second_email()
    {
        Appointment(Utc(11, 10, 10), DepositStatus.Forfeited);
        await _db.SaveChangesAsync();
        await Generator().RunAsync(November, overwrite: false, default);
        Appointment(Utc(11, 11, 10), DepositStatus.Forfeited); // arrives later: history is not rewritten
        await _db.SaveChangesAsync();

        OwnerMonthlyRunResult second = await Generator().RunAsync(November, overwrite: false, default);

        second.Unchanged.Should().Be(1);
        _db.OwnerMonthlyReports.Single().DepositsKeptCount.Should().Be(1);
        await _notifications.ReceivedWithAnyArgs(1).SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task An_admin_rerun_overwrites_with_fresh_numbers_never_emails_and_is_idempotent()
    {
        Appointment(Utc(11, 10, 10), DepositStatus.Forfeited);
        await _db.SaveChangesAsync();
        await Generator().RunAsync(November, overwrite: false, default);
        Appointment(Utc(11, 11, 10), DepositStatus.Forfeited);
        await _db.SaveChangesAsync();
        _notifications.ClearReceivedCalls();

        OwnerMonthlyRunResult first = await Generator().RunAsync(November, overwrite: true, default);
        OwnerMonthlyRunResult again = await Generator().RunAsync(November, overwrite: true, default);

        first.Overwritten.Should().Be(1);
        again.Overwritten.Should().Be(1);
        _db.OwnerMonthlyReports.Single().DepositsKeptCount.Should().Be(2);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task A_suspended_or_closed_studio_and_one_created_after_the_month_get_no_report()
    {
        _studio.IsActive = false;
        _db.Studios.Add(new Studio { Name = "Closed", Slug = "closed", Currency = "EUR", ClosedAt = Utc(10, 1, 0), CreatedAt = Utc(1, 1, 0) });
        _db.Studios.Add(new Studio { Name = "New", Slug = "new", Currency = "EUR", CreatedAt = Utc(12, 1, 0) });
        await _db.SaveChangesAsync();

        OwnerMonthlyRunResult result = await Generator().RunAsync(November, overwrite: false, default);

        result.Created.Should().Be(0);
        _db.OwnerMonthlyReports.Should().BeEmpty();
    }

    [Fact]
    public async Task The_rerun_handler_records_what_it_did_for_the_audit_row()
    {
        RerunOwnerMonthlyReportsCommand command = new("2026-11");

        await new RerunOwnerMonthlyReportsHandler(Generator()).Handle(command, default);

        command.Created.Should().Be(1);
        command.Overwritten.Should().Be(0);
        command.AuditAction.Should().Be(AuditActions.OwnerMonthlyReportsRerun);
        _db.OwnerMonthlyReports.Single().Month.Should().Be(November);
    }

    [Theory]
    [InlineData("2027-01-01T07:00:00Z", "2026-12-01")] // 08:00 Tirane on 1 Jan
    [InlineData("2026-11-30T23:30:00Z", "2026-11-01")] // already 1 Dec in Tirane
    [InlineData("2026-11-30T22:30:00Z", "2026-10-01")] // still 30 Nov in Tirane
    public void The_job_reports_the_month_before_in_Tirane_time(string utcNow, string expected)
    {
        DateOnly month = OwnerMonthlyReportGenerator.PreviousMonth(DateTimeOffset.Parse(utcNow).UtcDateTime);

        month.Should().Be(DateOnly.Parse(expected));
    }

    [Theory]
    [InlineData("2026-11", true)]
    [InlineData("2025-01", true)]
    [InlineData("2026-12", false)] // not ended yet
    [InlineData("2026-13", false)]
    [InlineData("November", false)]
    [InlineData("", false)]
    public void The_rerun_validator_takes_an_ended_month_as_yyyy_MM(string month, bool valid)
    {
        RerunOwnerMonthlyReportsValidator validator = new(new FixedTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero)));

        validator.Validate(new RerunOwnerMonthlyReportsCommand(month)).IsValid.Should().Be(valid);
    }

    [Fact]
    public void Lek_amounts_are_whole_and_a_studio_without_a_currency_still_gets_a_number()
    {
        OwnerMonthlyReportEmail.Amount(1500m, "ALL").Should().Be("1,500 ALL");
        OwnerMonthlyReportEmail.Amount(12.5m, "EUR").Should().Be("12.50 EUR");
        OwnerMonthlyReportEmail.Amount(12.5m, "").Should().Be("12.50");
    }

    [Theory]
    [InlineData("AppointmentReminder", NotificationKinds.Reminder)]
    [InlineData("ManualReminder", NotificationKinds.Reminder)]
    [InlineData("AppointmentConfirmation", null)]
    public void Reminder_kinds_by_fallback_path(string path, string? kind) =>
        NotificationKinds.ForPath(path).Should().Be(kind);
}
