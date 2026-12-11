using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

// RUN8 Phase 11: the platform-admin reminders. Each milestone once ever, the email volume once a UTC day, test studios
// never counted (Phi's test studio has a real, succeeded charge since 11 Dec: SMK1).
public class CheckPlatformAlertsHandlerTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 20, 15, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private DateTimeOffset _now = Now;

    public CheckPlatformAlertsHandlerTests()
    {
        _identity.GetEmailsInRoleAsync("admin", Arg.Any<CancellationToken>())
            .Returns(new List<string> { "admin@tattooos.test" });
    }

    private async Task<PlatformAlertsRun> RunAsync()
    {
        PlatformAlertsRun run = await new CheckPlatformAlertsHandler(
                _db, _notifications, _identity, _realtime, new FixedTimeProvider(_now),
                NullLogger<CheckPlatformAlertsHandler>.Instance)
            .Handle(new CheckPlatformAlertsCommand(), default);
        _db.ChangeTracker.Clear();
        return run;
    }

    private void SeedCharge(Guid studioId, DateTime paidAt, decimal amount = 400m, string? chargeId = "chg")
    {
        _db.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studioId,
            PokChargeId = chargeId is null ? null : $"{chargeId}-{Guid.NewGuid():N}",
            AmountPaid = amount,
            Currency = "all",
            PaidAt = paidAt,
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    private void SeedEmails(int count, DateTime sentAt, bool success = true, NotificationChannel channel = NotificationChannel.Email)
    {
        for (int i = 0; i < count; i++)
            _db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = Guid.NewGuid(),
                RecipientType = NotificationRecipientType.Client,
                Channel = channel,
                Body = "x",
                IsSuccess = success,
                SentAt = sentAt,
            });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    private List<NotificationLog> Alerts(string kind) => _db.NotificationLogs.IgnoreQueryFilters().AsNoTracking()
        .Where(n => n.RecipientType == NotificationRecipientType.Admin && n.Kind == kind).ToList();

    private Task AdminEmailed(string subject, int times = 1) =>
        _notifications.Received(times).SendEmailAsync("admin@tattooos.test", subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    // ---- first paying studio ----

    [Fact]
    public async Task Phis_test_studio_with_its_real_charge_never_counts_as_the_first_paying_studio()
    {
        SeedCharge(PlatformTestStudios.PhisTestStudioId, Now.UtcDateTime.AddDays(-40));
        SeedCharge(new Guid("bbbb0001-0000-0000-0000-000000000000"), Now.UtcDateTime.AddDays(-30)); // seeded demo studio

        PlatformAlertsRun run = await RunAsync();

        run.FirstPaying.Should().BeFalse();
        run.PayingStudios.Should().Be(0);
        Alerts(CheckPlatformAlertsHandler.FirstPayingKind).Should().BeEmpty();
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task The_first_real_paying_studio_sends_one_notice_bell_and_email_and_never_again()
    {
        Guid studio = Guid.NewGuid();
        SeedCharge(PlatformTestStudios.PhisTestStudioId, Now.UtcDateTime.AddDays(-40));
        SeedCharge(studio, Now.UtcDateTime.AddHours(-1));

        (await RunAsync()).FirstPaying.Should().BeTrue();
        (await RunAsync()).FirstPaying.Should().BeFalse("once, ever");
        SeedCharge(Guid.NewGuid(), Now.UtcDateTime);
        (await RunAsync()).FirstPaying.Should().BeFalse();

        NotificationLog alert = Alerts(CheckPlatformAlertsHandler.FirstPayingKind).Should().ContainSingle().Subject;
        alert.Subject.Should().Be("First paying studio: switch on the database standby and raise the spend alert to about $90");
        alert.StudioId.Should().Be(studio, "the notice names the studio that paid first");
        alert.Channel.Should().Be(NotificationChannel.Email);
        alert.IsSuccess.Should().BeTrue();
        await AdminEmailed(CheckPlatformAlertsHandler.FirstPayingText);
        await _realtime.Received(1).NotifyAdminsAsync("NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_charge_of_zero_or_without_a_POK_charge_is_not_a_paying_studio()
    {
        SeedCharge(Guid.NewGuid(), Now.UtcDateTime, amount: 0m);
        SeedCharge(Guid.NewGuid(), Now.UtcDateTime, chargeId: null);

        (await RunAsync()).FirstPaying.Should().BeFalse();
    }

    // ---- 10 paying studios ----

    [Fact]
    public async Task Ten_real_paying_studios_send_the_Resend_and_PB6_reminder_once_test_studios_not_counted()
    {
        for (int i = 0; i < 9; i++) SeedCharge(Guid.NewGuid(), Now.UtcDateTime.AddDays(-20 + i));
        SeedCharge(PlatformTestStudios.PhisTestStudioId, Now.UtcDateTime.AddDays(-40));

        PlatformAlertsRun nine = await RunAsync();
        nine.PayingStudios.Should().Be(9, "the test studio is not the tenth");
        nine.TenPaying.Should().BeFalse();

        Guid tenth = Guid.NewGuid();
        SeedCharge(tenth, Now.UtcDateTime);
        (await RunAsync()).TenPaying.Should().BeTrue();
        (await RunAsync()).TenPaying.Should().BeFalse("once, ever");

        NotificationLog alert = Alerts(CheckPlatformAlertsHandler.TenPayingKind).Should().ContainSingle().Subject;
        alert.StudioId.Should().Be(tenth);
        alert.Subject.Should().Be("10 paying studios: upgrade Resend to Pro ($20 a month, no daily limit), as you asked on 10 Dec");
        alert.Body.Should().Contain("Build the deposit fee/net and refund history (PB6) before about 10 studios connect POK.");
        await AdminEmailed(CheckPlatformAlertsHandler.TenPayingText);
    }

    // ---- email volume ----

    [Fact]
    public async Task Sixty_nine_emails_today_send_nothing()
    {
        SeedEmails(69, Now.UtcDateTime.AddHours(-2));
        SeedEmails(10, Now.UtcDateTime.AddDays(-1));                      // yesterday
        SeedEmails(10, Now.UtcDateTime.AddHours(-1), success: false);     // failed
        SeedEmails(10, Now.UtcDateTime.AddHours(-1), channel: NotificationChannel.Sms);

        PlatformAlertsRun run = await RunAsync();

        run.EmailsToday.Should().Be(69);
        run.EmailVolume.Should().BeFalse();
    }

    [Fact]
    public async Task Seventy_emails_today_send_the_reminder_once_that_day_and_again_on_a_later_day()
    {
        SeedEmails(70, Now.UtcDateTime.AddHours(-2));

        (await RunAsync()).EmailVolume.Should().BeTrue();
        SeedEmails(5, Now.UtcDateTime.AddMinutes(-1));
        (await RunAsync()).EmailVolume.Should().BeFalse("at most once a UTC day");

        NotificationLog alert = Alerts(CheckPlatformAlertsHandler.EmailVolumeKind).Should().ContainSingle().Subject;
        alert.Body.Should().Contain(
            "Today&#39;s emails reached 70 of Resend&#39;s 100-a-day free limit. At 100, every studio&#39;s booking emails stop until tomorrow. Upgrade Resend to Pro.");
        alert.RecipientId.Should().BeNull("the reminder is about the platform, not one studio");
        await AdminEmailed(CheckPlatformAlertsHandler.EmailVolumeSubject);

        _now = Now.AddDays(1);
        SeedEmails(70, _now.UtcDateTime.AddHours(-1));
        (await RunAsync()).EmailVolume.Should().BeTrue("a new UTC day");
        Alerts(CheckPlatformAlertsHandler.EmailVolumeKind).Should().HaveCount(2);
    }

    [Fact]
    public async Task A_failed_admin_email_still_leaves_the_bell_notice_and_is_not_repeated()
    {
        SeedEmails(70, Now.UtcDateTime.AddHours(-2));
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("quota")));

        (await RunAsync()).EmailVolume.Should().BeTrue();
        (await RunAsync()).EmailVolume.Should().BeFalse();

        Alerts(CheckPlatformAlertsHandler.EmailVolumeKind).Should().ContainSingle().Which.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Test_studios_are_Phis_test_studio_and_the_seeded_bbbb_ids_only()
    {
        PlatformTestStudios.IsTest(new Guid("09aa7d0c-482e-4cc2-a462-287cb9b744bb")).Should().BeTrue();
        PlatformTestStudios.IsTest(new Guid("bbbb0002-0000-0000-0000-000000000000")).Should().BeTrue();
        PlatformTestStudios.IsTest(new Guid("09aa7d0c-482e-4cc2-a462-287cb9b744bc")).Should().BeFalse();
        PlatformTestStudios.IsTest(new Guid("abbb0001-0000-0000-0000-000000000000")).Should().BeFalse();
    }
}
