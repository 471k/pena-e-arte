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
        // RUN17: the charges are also items to invoice, with their own notices; every notice row is pushed live once.
        int pushed = _realtime.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IRealtimeNotifier.NotifyAdminsAsync));
        pushed.Should().Be(_db.NotificationLogs.IgnoreQueryFilters().Count(n => n.RecipientType == NotificationRecipientType.Admin));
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

        run.SentToday.Should().Be(69);
        run.SendVolume.Should().BeFalse();
    }

    [Fact]
    public async Task Seventy_emails_today_send_the_reminder_once_that_day_and_again_on_a_later_day()
    {
        SeedEmails(70, Now.UtcDateTime.AddHours(-2));

        (await RunAsync()).SendVolume.Should().BeTrue();
        SeedEmails(5, Now.UtcDateTime.AddMinutes(-1));
        (await RunAsync()).SendVolume.Should().BeFalse("at most once a UTC day");

        NotificationLog alert = Alerts(CheckPlatformAlertsHandler.SendVolumeKind).Should().ContainSingle().Subject;
        alert.Body.Should().Contain(
            "Today&#39;s emails reached 70 of Resend&#39;s 100-a-day free limit. At 100, every studio&#39;s booking emails stop until tomorrow. Upgrade Resend to Pro.");
        alert.RecipientId.Should().BeNull("the reminder is about the platform, not one studio");
        await AdminEmailed(CheckPlatformAlertsHandler.EmailVolumeSubject);

        _now = Now.AddDays(1);
        SeedEmails(70, _now.UtcDateTime.AddHours(-1));
        (await RunAsync()).SendVolume.Should().BeTrue("a new UTC day");
        Alerts(CheckPlatformAlertsHandler.SendVolumeKind).Should().HaveCount(2);
    }

    [Fact]
    public async Task A_failed_admin_email_still_leaves_the_bell_notice_and_is_not_repeated()
    {
        SeedEmails(70, Now.UtcDateTime.AddHours(-2));
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("quota")));

        (await RunAsync()).SendVolume.Should().BeTrue();
        (await RunAsync()).SendVolume.Should().BeFalse();

        Alerts(CheckPlatformAlertsHandler.SendVolumeKind).Should().ContainSingle().Which.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Test_studios_are_Phis_test_studio_the_Meta_reviewers_and_the_seeded_bbbb_ids_only()
    {
        PlatformTestStudios.IsTest(new Guid("09aa7d0c-482e-4cc2-a462-287cb9b744bb")).Should().BeTrue();
        PlatformTestStudios.IsTest(new Guid("d97e718d-7102-4153-a7f4-6637851da832")).Should().BeTrue();
        PlatformTestStudios.IsTest(new Guid("bbbb0002-0000-0000-0000-000000000000")).Should().BeTrue();
        PlatformTestStudios.IsTest(new Guid("09aa7d0c-482e-4cc2-a462-287cb9b744bc")).Should().BeFalse();
        PlatformTestStudios.IsTest(new Guid("abbb0001-0000-0000-0000-000000000000")).Should().BeFalse();
    }

    // ---- RUN17 (D5): invoices to issue ----

    private Guid SeedStudioWithPersonalNumber(string name)
    {
        Studio studio = new() { Name = name, Slug = name.ToLowerInvariant().Replace(' ', '-') };
        _db.Studios.Add(studio);
        StudioBillingDetails details = BillingDetailsTestData.Complete(studio.Id);
        details.BillingName = "Test Owner";
        details.Nipt = null;
        details.EncryptedPersonalNumber = BillingDetailsTestData.Protector().Protect(BillingDetailsTestData.FakePersonalNumber);
        details.PersonalNumberLast3 = "99Z";
        _db.StudioBillingDetails.Add(details);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return studio.Id;
    }

    private string EverythingSentAndStored()
    {
        IEnumerable<string> emails = _notifications.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(INotificationService.SendEmailAsync))
            .SelectMany(c => c.GetArguments().OfType<string>());
        IEnumerable<string> rows = _db.NotificationLogs.IgnoreQueryFilters().AsNoTracking()
            .Select(n => n.Subject + "\n" + n.Body).ToList();
        return string.Join("\n", emails.Concat(rows));
    }

    [Fact]
    public async Task A_new_item_to_invoice_emails_the_admins_once_with_the_studio_name_and_never_the_buyer()
    {
        Guid studio = SeedStudioWithPersonalNumber("Ink Lab");
        SeedCharge(studio, Now.UtcDateTime.AddMinutes(-5));

        PlatformAlertsRun run = await RunAsync();

        run.NewInvoiceItems.Should().Be(1);
        NotificationLog notice = Alerts(CheckPlatformAlertsHandler.InvoiceNewKind).Should().ContainSingle().Subject;
        notice.Subject.Should().Be("New invoice to issue: Ink Lab");
        notice.StudioId.Should().Be(studio);
        // 20 Jan 2027 14:55 UTC is 15:55 in Tirana; due 72 hours later.
        notice.Body.Should().Contain("Card payment for Ink Lab: received 20 Jan 2027 15:55, due by 23 Jan 2027 15:55 (Tirana time).");
        await AdminEmailed("New invoice to issue: Ink Lab");

        string everything = EverythingSentAndStored();
        everything.Should().NotContain(BillingDetailsTestData.FakePersonalNumber).And.NotContain("99Z")
            .And.NotContain("Test Owner").And.NotContain("Rruga");

        (await RunAsync()).NewInvoiceItems.Should().Be(0, "each item is announced once");
        Alerts(CheckPlatformAlertsHandler.InvoiceNewKind).Should().ContainSingle();
    }

    // RUN18 add-on (CASH-INVOICE-TIMING, D4): a cash activation is invoiced at the moment of payment, so its item is
    // overdue as soon as it has no NIVF; a bank transfer keeps the 72 hours.
    private void SeedManualActivation(Guid studioId, DateTime at, ManualPaymentMethod? method)
    {
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = Guid.NewGuid(),
            StudioId = studioId,
            OccurredAt = at,
            Type = RevenueEventType.New,
            MrrBefore = 0m,
            MrrAfter = 29m,
            Currency = "eur",
            Source = nameof(Pena_e_Arte.Application.Billing.Commands.ActivateSubscriptionManuallyHandler),
            PaymentMethod = method,
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task A_cash_activation_is_announced_as_due_now_and_counted_overdue_at_once_a_transfer_keeps_72_hours()
    {
        SeedManualActivation(SeedStudioWithPersonalNumber("Ink Lab"), Now.UtcDateTime.AddMinutes(-5), ManualPaymentMethod.Cash);
        SeedManualActivation(SeedStudioWithPersonalNumber("Black Rose"), Now.UtcDateTime.AddMinutes(-5), ManualPaymentMethod.BankTransfer);
        SeedManualActivation(SeedStudioWithPersonalNumber("Calm"), Now.UtcDateTime.AddMinutes(-5), null);

        PlatformAlertsRun run = await RunAsync();

        run.NewInvoiceItems.Should().Be(3);
        NotificationLog notice = Alerts(CheckPlatformAlertsHandler.InvoiceNewKind).Should().ContainSingle().Subject;
        // 14:55 UTC is 15:55 in Tirana. Cash: due at the moment of payment. Transfer and not recorded: 72 hours.
        notice.Body.Should()
            .Contain("Cash invoice (issue now, at the moment of payment) for Ink Lab: received 20 Jan 2027 15:55, due by 20 Jan 2027 15:55 (Tirana time).")
            .And.Contain("Manual activation paid by bank transfer for Black Rose: received 20 Jan 2027 15:55, due by 23 Jan 2027 15:55 (Tirana time).")
            .And.Contain("Manual activation (cash or transfer, not recorded) for Calm: received 20 Jan 2027 15:55, due by 23 Jan 2027 15:55 (Tirana time).");

        // 16:00 in Tirana, after 08:00: the daily line counts the cash item as overdue already, the others as not yet due.
        run.InvoiceDaily.Should().BeTrue();
        NotificationLog line = Alerts(CheckPlatformAlertsHandler.InvoiceDailyKind).Should().ContainSingle().Subject;
        line.Subject.Should().Be("Invoices to issue: 1 overdue, 0 due within 24 hours");
        line.Body.Should().Contain("Studios: Ink Lab.");
    }

    [Fact]
    public async Task Several_new_items_go_in_one_email()
    {
        SeedCharge(SeedStudioWithPersonalNumber("Ink Lab"), Now.UtcDateTime.AddMinutes(-5));
        SeedCharge(SeedStudioWithPersonalNumber("Black Rose"), Now.UtcDateTime.AddMinutes(-3));

        (await RunAsync()).NewInvoiceItems.Should().Be(2);

        NotificationLog notice = Alerts(CheckPlatformAlertsHandler.InvoiceNewKind).Should().ContainSingle().Subject;
        notice.Subject.Should().Be("2 new invoices to issue");
        notice.Body.Should().Contain("Ink Lab").And.Contain("Black Rose");
        _db.FiscalInvoiceRecords.Should().HaveCount(2).And.OnlyContain(r => r.DueNoticeSentAt == Now.UtcDateTime && r.Nivf == null);
    }

    [Fact]
    public async Task A_test_studios_item_reminds_nobody()
    {
        SeedCharge(PlatformTestStudios.PhisTestStudioId, Now.UtcDateTime.AddDays(-5));

        PlatformAlertsRun run = await RunAsync();

        run.NewInvoiceItems.Should().Be(0);
        run.InvoiceDaily.Should().BeFalse();
        Alerts(CheckPlatformAlertsHandler.InvoiceNewKind).Should().BeEmpty();
    }

    [Fact]
    public async Task The_daily_line_names_overdue_and_soon_due_studios_once_a_Tirana_day_from_8_oclock()
    {
        SeedCharge(SeedStudioWithPersonalNumber("Ink Lab"), new DateTime(2027, 1, 16, 10, 0, 0, DateTimeKind.Utc));    // overdue
        SeedCharge(SeedStudioWithPersonalNumber("Black Rose"), new DateTime(2027, 1, 18, 12, 0, 0, DateTimeKind.Utc)); // due 21 Jan 12:00 UTC
        SeedCharge(SeedStudioWithPersonalNumber("Calm"), new DateTime(2027, 1, 20, 6, 0, 0, DateTimeKind.Utc));        // due later

        _now = new DateTimeOffset(2027, 1, 21, 6, 30, 0, TimeSpan.Zero); // 07:30 in Tirana: too early
        (await RunAsync()).InvoiceDaily.Should().BeFalse();

        _now = new DateTimeOffset(2027, 1, 21, 7, 0, 0, TimeSpan.Zero);  // 08:00 in Tirana
        (await RunAsync()).InvoiceDaily.Should().BeTrue();
        NotificationLog line = Alerts(CheckPlatformAlertsHandler.InvoiceDailyKind).Should().ContainSingle().Subject;
        line.Subject.Should().Be("Invoices to issue: 1 overdue, 1 due within 24 hours");
        line.Body.Should().Contain("Studios: Ink Lab, Black Rose.").And.NotContain("Calm");
        EverythingSentAndStored().Should().NotContain(BillingDetailsTestData.FakePersonalNumber);

        _now = new DateTimeOffset(2027, 1, 21, 22, 59, 0, TimeSpan.Zero); // 23:59 in Tirana, same day
        (await RunAsync()).InvoiceDaily.Should().BeFalse("once a Tirana day");

        _now = new DateTimeOffset(2027, 1, 22, 7, 0, 0, TimeSpan.Zero);
        (await RunAsync()).InvoiceDaily.Should().BeTrue("a new Tirana day");
    }

    // ---- CASH-PLANS: unpaid cash and bank transfer plans ----

    private Guid SeedCashPlan(
        string name, DateTime paidUntil, DateTime? toldAt = null, bool excluded = false, Guid? studioId = null)
    {
        Plan plan = new() { Name = "Solo" };
        Studio studio = new() { Id = studioId ?? Guid.NewGuid(), Name = name, Slug = name.ToLowerInvariant().Replace(' ', '-'), IsActive = true };
        _db.Plans.Add(plan);
        _db.Studios.Add(studio);
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = 20m,
            CurrentPeriodEnd = paidUntil,
            CashNoticeFor = toldAt is null ? null : paidUntil,
            CashNoticeAt = toldAt,
            DunningExcludedManually = excluded,
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return studio.Id;
    }

    private static DateTimeOffset At(int day, int utcHour, int minute = 0) => new(2027, 1, day, utcHour, minute, 0, TimeSpan.Zero);

    [Fact]
    public async Task An_unpaid_plan_is_announced_once_when_it_starts_and_again_the_day_before_it_moves()
    {
        Guid studio = SeedCashPlan("Ink Lab", paidUntil: new DateTime(2027, 1, 19, 22, 30, 0, DateTimeKind.Utc));

        _now = At(20, 6, 58); // 07:58 in Tirana
        (await RunAsync()).CashUnpaid.Should().BeFalse("not before 08:00");

        _now = At(20, 7, 3);
        (await RunAsync()).CashUnpaid.Should().BeTrue();
        NotificationLog first = Alerts(CheckPlatformAlertsHandler.CashUnpaidKind).Should().ContainSingle().Subject;
        first.Subject.Should().Be("Unpaid plan: Ink Lab");
        first.StudioId.Should().Be(studio);
        first.Body.Should().Contain(
            "Ink Lab: the month paid on Solo ended on 19 January 2027. Record the payment, or it moves to Free on 27 January 2027.");
        await AdminEmailed("Unpaid plan: Ink Lab");

        // The owner was told at 08:17 that morning.
        Subscription row = _db.Subscriptions.Single(s => s.StudioId == studio);
        row.CashNoticeFor = row.CurrentPeriodEnd;
        row.CashNoticeAt = At(20, 7, 17).UtcDateTime;
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        foreach (int quietDay in new[] { 20, 21, 25 })
        {
            _now = At(quietDay, 9);
            (await RunAsync()).CashUnpaid.Should().BeFalse($"nothing new on the {quietDay}th");
        }

        _now = At(26, 7, 3);
        (await RunAsync()).CashUnpaid.Should().BeTrue("it moves tomorrow");
        (await RunAsync()).CashUnpaid.Should().BeFalse("at most once a Tirana day");
        Alerts(CheckPlatformAlertsHandler.CashUnpaidKind).Should().HaveCount(2)
            .And.OnlyContain(a => a.Body.Contains("moves to Free on 27 January 2027"));
    }

    [Fact]
    public async Task While_the_owners_first_email_cannot_be_sent_the_alert_says_so_every_day()
    {
        Guid studio = SeedCashPlan("Ink Lab", paidUntil: new DateTime(2027, 1, 19, 22, 30, 0, DateTimeKind.Utc));
        _db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studio,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Kind = Pena_e_Arte.Domain.Constants.NotificationKinds.CashPlanEnded,
            Body = "x",
            SentAt = At(20, 7, 17).UtcDateTime,
            IsSuccess = false,
        });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        foreach (int day in new[] { 20, 21, 22 })
        {
            _now = At(day, 8);
            (await RunAsync()).CashUnpaid.Should().BeTrue($"on the {day}th the owner still doesn't know");
        }

        Alerts(CheckPlatformAlertsHandler.CashUnpaidKind).Should().HaveCount(3).And.OnlyContain(a =>
            a.Body.Contains("The email to the owner couldn&#39;t be sent, so it stays on Solo until one goes out."));
    }

    [Fact]
    public async Task Excluded_paid_and_test_studios_are_not_announced()
    {
        SeedCashPlan("Excluded", Now.UtcDateTime.AddDays(-1), excluded: true);
        SeedCashPlan("Paid", Now.UtcDateTime.AddDays(1));
        SeedCashPlan("Phi", Now.UtcDateTime.AddDays(-1), studioId: PlatformTestStudios.PhisTestStudioId);

        (await RunAsync()).CashUnpaid.Should().BeFalse();
        Alerts(CheckPlatformAlertsHandler.CashUnpaidKind).Should().BeEmpty();
    }

    [Fact]
    public async Task Several_unpaid_plans_go_in_one_alert()
    {
        SeedCashPlan("Ink Lab", Now.UtcDateTime.AddDays(-1));
        SeedCashPlan("Black Rose", Now.UtcDateTime.AddDays(-2));

        (await RunAsync()).CashUnpaid.Should().BeTrue();

        NotificationLog alert = Alerts(CheckPlatformAlertsHandler.CashUnpaidKind).Should().ContainSingle().Subject;
        alert.Subject.Should().Be("2 unpaid plans (cash or bank transfer)");
        alert.Body.Should().Contain("Ink Lab: ").And.Contain("Black Rose: ");
    }
}
