using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments.Readiness;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// PB2: the daily "get ready" email. One per appointment, only for a confirmed appointment about two days ahead that
/// still has something the client can do in the app, and only while the studio has it on.
/// </summary>
public class ReadinessReminderSenderTests
{
    private const string BaseUrl = "https://app.example.test";
    private const string ClientEmail = "zamira@example.test";

    // 09:00 in Tirane on Tuesday 8 December 2026 (UTC+1).
    private static readonly DateTimeOffset RunAt = new(2026, 12, 8, 8, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly INotificationPreferenceService _prefs = Substitute.For<INotificationPreferenceService>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();
    private readonly ListLogger<ReadinessReminderSender> _logger = new();
    private readonly MutableTimeProvider _time = new(RunAt);
    private readonly Studio _studio;
    private readonly Guid _clientId = Guid.NewGuid();
    private readonly List<(string To, string Subject, string Body)> _emails = [];

    public ReadinessReminderSenderTests()
    {
        _studio = new Studio { Name = "Ink & Iron", Slug = "ink-iron", OwnerEmail = "owner@example.test", Timezone = "Europe/Tirane" };
        _db.Studios.Add(_studio);
        _db.Clients.Add(new Client
        {
            Id = _clientId,
            StudioId = _studio.Id,
            UserId = Guid.NewGuid(),
            FirstName = "Zamira",
            LastName = "Hoxhaj",
            Email = ClientEmail,
        });
        _db.SaveChanges();
        _settings.BaseUrl.Returns(BaseUrl);
        _prefs.IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<NotificationType>(), Arg.Any<NotificationChannel>(), Arg.Any<CancellationToken>())
            .Returns(true);
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _emails.Add((call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2)));
                return Task.CompletedTask;
            });
    }

    private Task<ReadinessReminderRunResult> Run() =>
        new ReadinessReminderSender(_db, _tenant, _notifications, _prefs, _settings, _time, _logger).RunAsync(default);

    [Fact]
    public async Task AConfirmedAppointmentTwoDaysAhead_WithThingsLeftToDo_GetsOneEmailListingThemWithLinks()
    {
        // 14:30 UTC on Thursday 10 December is 15:30 in Tirane.
        Guid id = await SeedAppointment(
            new DateTime(2026, 12, 10, 14, 30, 0, DateTimeKind.Utc), intake: true, consent: true, reference: true, deposit: true);

        ReadinessReminderRunResult result = await Run();

        result.Should().Be(new ReadinessReminderRunResult(Sent: 1, Failed: 0, NothingToDo: 0, AlreadySent: 0, StudiosTurnedOff: 0));
        (string to, string subject, string body) = _emails.Should().ContainSingle().Subject;
        to.Should().Be(ClientEmail);
        subject.Should().Be("Get ready for your appointment on Thu, 10 Dec 2026 at 15:30");
        body.Should().Contain("Hi Zamira,").And.Contain("Ink &amp; Iron").And.Contain("Thursday, 10 December 2026 at 15:30");
        body.Should().Contain($"<a href=\"{BaseUrl}/my-appointments/{id}\">Pay your deposit</a>");
        body.Should().Contain($"<a href=\"{BaseUrl}/forms/intake/new?appointmentId={id}\">Fill in the intake form</a>");
        body.Should().Contain($"<a href=\"{BaseUrl}/forms/consent/new?appointmentId={id}\">Sign the consent form</a>");
        body.Should().Contain($"<a href=\"{BaseUrl}/my-appointments/{id}#reference-images\">Add a reference image</a>");
        body.Should().NotContain("No account yet");

        NotificationLog log = await _db.NotificationLogs.SingleAsync();
        log.Should().BeEquivalentTo(new
        {
            StudioId = _studio.Id,
            RecipientId = (Guid?)_clientId,
            RecipientType = NotificationRecipientType.Client,
            Channel = NotificationChannel.Email,
            Subject = subject,
            SentAt = (DateTime?)RunAt.UtcDateTime,
            IsSuccess = true,
            AppointmentId = (Guid?)id,
            Kind = NotificationKinds.ReadinessReminder,
        });
        await _notifications.DidNotReceiveWithAnyArgs().SendSmsAsync(default!, default!, default);
    }

    [Fact]
    public async Task OnlyWhatIsStillOutstanding_IsListed()
    {
        Guid id = await SeedAppointment(RunAt.UtcDateTime.AddHours(48), intake: true, consent: true);
        _db.IntakeForms.Add(new IntakeForm { StudioId = _studio.Id, ClientId = _clientId, AppointmentId = id, SubmittedAt = RunAt.UtcDateTime, FormData = "{}" });
        await _db.SaveChangesAsync();

        await Run();

        string body = _emails.Single().Body;
        body.Should().Contain("Sign the consent form").And.NotContain("intake form");
    }

    [Fact]
    public async Task ItIsSentOncePerAppointment_HoweverOftenTheJobRuns()
    {
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);

        await Run();
        ReadinessReminderRunResult again = await Run();
        _time.Advance(TimeSpan.FromHours(2));
        ReadinessReminderRunResult later = await Run();

        _emails.Should().ContainSingle();
        again.Should().Be(new ReadinessReminderRunResult(0, 0, 0, AlreadySent: 1, 0));
        later.AlreadySent.Should().Be(1);
        (await _db.NotificationLogs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task NothingIsSent_WhenTheClientIsReady()
    {
        Guid id = await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true, reference: true);
        _db.ConsentForms.Add(new ConsentForm { StudioId = _studio.Id, ClientId = _clientId, AppointmentId = id, SignedAt = RunAt.UtcDateTime });
        _db.AppointmentAttachments.Add(new AppointmentAttachment { StudioId = _studio.Id, AppointmentId = id, ImageUrl = "https://x/y.jpg", Category = AppointmentAttachmentCategory.Reference });
        await SeedAppointment(RunAt.UtcDateTime.AddHours(50)); // a service that asks for nothing
        await _db.SaveChangesAsync();

        ReadinessReminderRunResult result = await Run();

        _emails.Should().BeEmpty();
        result.NothingToDo.Should().Be(2);
        (await _db.NotificationLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task NothingIsSent_WhenTheOnlyThingLeftIsNotSomethingTheClientCanDoInTheApp()
    {
        // A deposit the client chose to pay in cash at the studio: outstanding, but no link can settle it.
        Guid id = await SeedAppointment(RunAt.UtcDateTime.AddHours(48), deposit: true);
        _db.Payments.Add(new Payment { StudioId = _studio.Id, AppointmentId = id, ClientId = _clientId, Amount = 50m, Currency = "EUR", Status = PaymentStatus.CashPending });
        await _db.SaveChangesAsync();

        ReadinessReminderRunResult result = await Run();

        _emails.Should().BeEmpty();
        result.NothingToDo.Should().Be(1);
    }

    [Fact]
    public async Task NothingIsSent_AndNoAppointmentIsRead_WhenTheStudioTurnedItOff()
    {
        _prefs.IsEnabledAsync(_studio.Id, NotificationType.ReadinessReminder, NotificationChannel.Email, Arg.Any<CancellationToken>())
            .Returns(false);
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);

        ReadinessReminderRunResult result = await Run();

        _emails.Should().BeEmpty();
        result.Should().Be(new ReadinessReminderRunResult(0, 0, 0, 0, StudiosTurnedOff: 1));
        _tenant.DidNotReceiveWithAnyArgs().SetTenant(default);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)]
    [InlineData(AppointmentStatus.Cancelled)]
    [InlineData(AppointmentStatus.Completed)]
    [InlineData(AppointmentStatus.NoShow)]
    public async Task OnlyConfirmedAppointments_AreReminded(AppointmentStatus status)
    {
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true, status: status);

        await Run();

        _emails.Should().BeEmpty();
    }

    [Theory]
    [InlineData(35.9, false)]
    [InlineData(36, true)]
    [InlineData(48, true)]
    [InlineData(61.9, true)]
    [InlineData(62, false)]
    [InlineData(96, false)]
    [InlineData(-1, false)]
    public async Task TheBandIs36To62HoursAhead(double hoursAhead, bool reminded)
    {
        await SeedAppointment(RunAt.UtcDateTime.AddHours(hoursAhead), consent: true);

        await Run();

        _emails.Should().HaveCount(reminded ? 1 : 0);
    }

    [Fact]
    public async Task EveryAppointment_IsSeenByExactlyOneEmail_AcrossDailyRuns_IncludingA25HourDay()
    {
        // The job runs at 09:00 Tirane wall-clock time: when the clocks go back, two runs are 25 hours apart.
        (ReadinessReminderSender.WindowEnd - ReadinessReminderSender.WindowStart).Should().BeGreaterThanOrEqualTo(TimeSpan.FromHours(25));
        List<Guid> ids = [];
        for (int halfHours = 2 * 62; halfHours < 2 * 62 + 2 * 49; halfHours++)
            ids.Add(await SeedAppointment(RunAt.UtcDateTime.AddMinutes(30 * halfHours), consent: true));

        foreach (int hoursToNextRun in new[] { 24, 25, 24, 23, 24, 24 })
        {
            await Run();
            _time.Advance(TimeSpan.FromHours(hoursToNextRun));
        }

        List<Guid?> reminded = await _db.NotificationLogs.Select(n => n.AppointmentId).ToListAsync();
        reminded.Should().BeEquivalentTo(ids.Select(id => (Guid?)id), "each appointment gets one reminder, none is skipped and none repeated");
    }

    [Fact]
    public async Task TheEmailShowsTheStudiosTime_EvenWhenThatIsAnotherDayThanUtc()
    {
        // 23:30 UTC on Wednesday 9 December is 00:30 on Thursday in Tirane.
        await SeedAppointment(new DateTime(2026, 12, 9, 23, 30, 0, DateTimeKind.Utc), consent: true);

        await Run();

        _emails.Single().Subject.Should().Be("Get ready for your appointment on Thu, 10 Dec 2026 at 00:30");
        _emails.Single().Body.Should().Contain("Thursday, 10 December 2026 at 00:30");
    }

    [Fact]
    public async Task AClientWithoutAnAccount_IsToldHowToGetOne()
    {
        Client guest = await _db.Clients.SingleAsync();
        guest.UserId = null;
        await _db.SaveChangesAsync();
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);

        await Run();

        _emails.Single().Body.Should().Contain("No account yet? Create one with this email address");
    }

    [Fact]
    public async Task AFailedSend_IsRecordedAsFailed_AndTriedAgainOnALaterRun_WithNoAddressInTheLog()
    {
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("smtp down"));

        ReadinessReminderRunResult first = await Run();

        first.Should().Be(new ReadinessReminderRunResult(0, Failed: 1, 0, 0, 0));
        (await _db.NotificationLogs.SingleAsync()).IsSuccess.Should().BeFalse();
        string.Join("\n", _logger.Entries.Select(e => e.Message)).Should().NotContain(ClientEmail).And.NotContain("Zamira");

        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        ReadinessReminderRunResult second = await Run();

        second.Sent.Should().Be(1);
        (await _db.NotificationLogs.CountAsync(n => n.IsSuccess)).Should().Be(1);
    }

    [Fact]
    public async Task AClientNameWithMarkup_IsEscapedInTheEmail()
    {
        Client client = await _db.Clients.SingleAsync();
        client.FirstName = "<b>Zed</b>";
        await _db.SaveChangesAsync();
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);

        await Run();

        _emails.Single().Body.Should().Contain("&lt;b&gt;Zed&lt;/b&gt;").And.NotContain("<b>Zed</b>");
    }

    [Fact]
    public async Task AClosedOrInactiveStudio_SendsNothing()
    {
        _studio.IsActive = false;
        await _db.SaveChangesAsync();
        await SeedAppointment(RunAt.UtcDateTime.AddHours(48), consent: true);

        await Run();

        _emails.Should().BeEmpty();
    }

    private async Task<Guid> SeedAppointment(
        DateTime date, bool intake = false, bool consent = false, bool reference = false, bool deposit = false,
        AppointmentStatus status = AppointmentStatus.Confirmed)
    {
        Service service = new()
        {
            StudioId = _studio.Id,
            Name = "Session",
            DurationMinutes = 120,
            IsActive = true,
            RequiresIntakeForm = intake,
            RequiresConsentForm = consent,
            RequiresReferenceImage = reference,
            RequiresDepositPaid = deposit,
        };
        Appointment appointment = new()
        {
            StudioId = _studio.Id,
            ClientId = _clientId,
            Service = service,
            Date = date,
            EndDate = date.AddMinutes(120),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Pending,
            DepositAmount = deposit ? 50m : 0m,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        return appointment.Id;
    }
}
