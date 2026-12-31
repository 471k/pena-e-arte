using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// CASH-PLANS: rule 6 of the sweep on MySQL. A month paid in cash or by bank transfer ends with no payment recorded: an
/// email three days before (CASH-MONTH-REMINDER), one at its end, another three days later, and the Free plan seven days
/// after the one at the end. Shares the sweep's own database, so each test starts with no subscription in it.
/// </summary>
[Collection("SubscriptionSweepDatabase")]
public class UnpaidCashPlanSweepTests(DatabaseFixture fixture) : IAsyncLifetime
{
    // January: Tirana is an hour ahead of UTC. The month ended in the evening of the 19th; the sweep runs at :17.
    private static readonly DateTime End = new(2027, 1, 19, 21, 30, 0, DateTimeKind.Utc);

    private readonly ListLogger<SubscriptionLifecycleSweepJob> _log = new();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly ConcurrentQueue<Email> _emails = new();
    private bool _emailsFail;
    private Exception _emailFault = new InvalidOperationException("the mail service is down");
    private Guid _freePlanId;

    private sealed record Email(string To, string Subject, string Body, string? ReplyTo);

    public async Task InitializeAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.SubscriptionRevenueEvents.ExecuteDeleteAsync();
        await db.SubscriptionRefunds.ExecuteDeleteAsync();
        await db.SubscriptionInvoicePayments.ExecuteDeleteAsync();
        await db.PokPeriodEndCharges.ExecuteDeleteAsync();
        await db.Subscriptions.ExecuteDeleteAsync();
        _freePlanId = await FreePlanSeed.EnsureAsync(fixture);

        _notifications.SendEmailAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (_emailsFail) return Task.FromException(_emailFault);
                _emails.Enqueue(new Email(call.ArgAt<string>(0), call.ArgAt<string>(1), call.ArgAt<string>(2), call.ArgAt<string?>(3)));
                return Task.CompletedTask;
            });
    }

    public Task DisposeAsync() => Task.CompletedTask;

    // ── One unpaid month from start to end ─────────────────────────────────────

    [Fact]
    public async Task An_unpaid_month_two_emails_then_Free_with_one_churn_row()
    {
        Guid studioId = await SeedAsync();

        // The night the month ended: nothing. The studio keeps its plan.
        await SweepAsync(At(19, 22));
        _emails.Should().BeEmpty();

        await SweepAsync(At(20, 7));
        Email first = _emails.Should().ContainSingle().Subject;
        first.Subject.Should().Be("Your Solo month has ended");
        first.Body.Should().Contain("ended on 19 January 2027. Your studio keeps Solo until 27 January 2027.");
        first.ReplyTo.Should().Be(PlatformContacts.SupportEmail);
        Subscription told = await LoadAsync(studioId);
        (told.CashNoticeFor, told.CashNoticeAt, told.CashReminderFor).Should().Be((End, At(20, 7), null));
        Log().Should().Contain($"SubscriptionLifecycleSweepJob {studioId}: unpaid cash plan, first email: sent");

        // Every hour until the 23rd: nothing more.
        for (int hour = 8; hour <= 18; hour++) await SweepAsync(At(20, hour));
        await SweepAsync(At(22, 12));
        _emails.Should().HaveCount(1);

        await SweepAsync(At(23, 7));
        _emails.Should().HaveCount(2);
        _emails.Last().Subject.Should().Be("Solo ends on 27 January 2027");
        await SweepAsync(At(23, 8));
        await SweepAsync(At(27, 7)); // the last day still counts
        _emails.Should().HaveCount(2);
        (await LoadAsync(studioId)).PlanId.Should().Be(told.PlanId);

        await SweepAsync(At(27, 18)); // 19:17 in Tirana
        Subscription free = await LoadAsync(studioId);
        free.PlanId.Should().Be(_freePlanId);
        free.Status.Should().Be(SubscriptionStatus.Active);
        free.BilledUnitAmount.Should().Be(0m);
        free.CurrentPeriodEnd.Should().BeAfter(End.AddYears(40), "Free never expires");
        _emails.Should().HaveCount(3);
        _emails.Last().Subject.Should().Be("Your studio is on the Free plan");
        _emails.Last().Body.Should().Contain("You can go back to Solo at any time.");
        Log().Should().Contain($"SubscriptionLifecycleSweepJob {studioId}: unpaid cash plan, seven days are over: moved to Free, churn recorded");
        Log().Last().Should().EndWith("moved, 1 churn row(s) recorded");

        await SweepAsync(At(28, 7));
        await SweepAsync(At(28, 8));
        _emails.Should().HaveCount(3);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        SubscriptionRevenueEvent churn = (await verify.SubscriptionRevenueEvents.Where(e => e.StudioId == studioId).ToListAsync())
            .Should().ContainSingle().Subject;
        churn.Type.Should().Be(RevenueEventType.Churn);
        (churn.MrrBefore, churn.MrrAfter, churn.PlanId).Should().Be((20m, 0m, told.PlanId));
        churn.Source.Should().Be(nameof(SubscriptionLifecycleSweepJob));
        AuditLogEntry audit = (await verify.AuditLogEntries.Where(a => a.StudioId == studioId).ToListAsync())
            .Should().ContainSingle().Subject;
        (audit.Action, audit.ActorUserId, audit.ActorRole).Should()
            .Be((AuditActions.SubscriptionMovedToFreeUnpaid, Guid.Empty, UnpaidCashPlanSteps.AuditActorRole));
        audit.Metadata.Should().Contain(told.PlanId.ToString()!).And.Contain("2027-01-19T21:30:00Z");
        List<NotificationLog> logged = await verify.NotificationLogs.Where(n => n.StudioId == studioId).OrderBy(n => n.SentAt).ToListAsync();
        logged.Should().HaveCount(3).And.OnlyContain(n => n.IsSuccess && n.RecipientType == NotificationRecipientType.Studio);
        logged[0].Kind.Should().Be(NotificationKinds.CashPlanEnded);
    }

    // Overdue long before this rule existed: the days start with the email, not with the end of the month.
    [Fact]
    public async Task A_studio_overdue_for_sixty_days_gets_seven_full_days()
    {
        Guid studioId = await SeedAsync(s => s.CurrentPeriodEnd = End.AddDays(-60));

        await SweepAsync(At(20, 7));
        _emails.Should().ContainSingle().Which.Body.Should().Contain("until 27 January 2027");
        await SweepAsync(At(26, 18));
        (await LoadAsync(studioId)).PlanId.Should().NotBe(_freePlanId);
        await SweepAsync(At(27, 18));
        (await LoadAsync(studioId)).PlanId.Should().Be(_freePlanId);
    }

    [Fact]
    public async Task Paying_ends_it_and_the_next_unpaid_month_starts_from_the_beginning()
    {
        Guid studioId = await SeedAsync();
        await SweepAsync(At(20, 7));

        DateTime nextEnd = End.AddMonths(1);
        await ChangeAsync(studioId, s => s.CurrentPeriodEnd = nextEnd); // the payment
        await SweepAsync(At(23, 7));
        await SweepAsync(At(27, 18));
        _emails.Should().ContainSingle("a paid studio hears nothing more");

        await SweepAsync(nextEnd.Date.AddDays(1).AddHours(7).AddMinutes(17));
        _emails.Should().HaveCount(2);
        _emails.Last().Subject.Should().Be("Your Solo month has ended");
        (await LoadAsync(studioId)).CashNoticeFor.Should().Be(nextEnd);
    }

    // The job has no current studio: what stops on Free is read for the one that moved, and only for that one.
    [Fact]
    public async Task The_last_email_says_what_stops_for_a_studio_that_uses_more_than_Free()
    {
        await SetFreeArtistSeatsAsync(1);
        try
        {
            Guid over = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });
            await using (AppDbContext db = fixture.CreateDbContext(over))
            {
                db.Artists.Add(new Artist { StudioId = over, FirstName = "Mira", LastName = "Hoxha", Email = $"{Guid.NewGuid():N}@a.test" });
                db.Artists.Add(new Artist { StudioId = over, FirstName = "Luan", LastName = "Hoxha", Email = $"{Guid.NewGuid():N}@a.test" });
                await db.SaveChangesAsync();
            }
            await SweepAsync(At(27, 18));
            _emails.Should().ContainSingle().Which.Body.Should().Contain("Your artists all stay, but you can&#39;t add another one: the plan has 1 artist seat.");

            _emails.Clear();
            await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });
            await SweepAsync(At(27, 18));
            _emails.Should().ContainSingle().Which.Body.Should().NotContain("artist");
        }
        finally
        {
            await SetFreeArtistSeatsAsync(null);
        }
    }

    [Fact]
    public async Task After_the_move_the_admin_can_put_the_studio_on_a_plan_again()
    {
        Guid studioId = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });
        Guid planId = (await LoadAsync(studioId)).PlanId!.Value;
        await SweepAsync(At(27, 18));
        Subscription free = await LoadAsync(studioId);
        free.PlanId.Should().Be(_freePlanId);

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            SubscriptionResponse activated = await new ActivateSubscriptionManuallyHandler(
                    db, BillingDetailsTestData.Protector(), new TestClock(At(29, 10)), NullLogger<ActivateSubscriptionManuallyHandler>.Instance)
                .Handle(new ActivateSubscriptionManuallyCommand(
                    studioId, planId, null, BillingDetailsTestData.NiptRequest(), "Cash", free.CurrentPeriodEnd), CancellationToken.None);
            activated.Renewal.Should().BeFalse("a new month from today");
        }

        Subscription again = await LoadAsync(studioId);
        again.PlanId.Should().Be(planId);
        again.CurrentPeriodEnd.Should().Be(At(29, 10).AddMonths(1));
        _emails.Clear();
        await SweepAsync(At(29, 11));
        _emails.Should().BeEmpty();
    }

    // ── Three days before the end (CASH-MONTH-REMINDER) ────────────────────────

    [Fact]
    public async Task Three_days_before_the_end_the_owner_gets_one_email_and_the_others_follow_as_before()
    {
        Guid studioId = await SeedAsync(); // ends on the 19th, 21:30 UTC

        await SweepAsync(At(16, 7)); // three days and fourteen hours before
        _emails.Should().BeEmpty();
        await SweepAsync(At(16, 22)); // within three days, but 23:17 in Tirana
        _emails.Should().BeEmpty();

        await SweepAsync(At(17, 7));
        Email before = _emails.Should().ContainSingle().Subject;
        before.Subject.Should().Be("Your Solo month ends on 19 January 2027");
        before.Body.Should().Contain("you lose no days by paying early");
        before.ReplyTo.Should().Be(PlatformContacts.SupportEmail);
        Subscription told = await LoadAsync(studioId);
        (told.CashEndsSoonFor, told.CashNoticeFor, told.Status).Should().Be((End, null, SubscriptionStatus.Active));
        Log().Should().Contain($"SubscriptionLifecycleSweepJob {studioId}: paid cash plan, email before the month ends: sent");
        Log().Last().Should().Contain("1 paid month(s) due an email before the end, 0 unpaid cash plan(s)").And.Contain("(1 email(s) sent, 0 failed, 0 moved)");

        for (int hour = 8; hour <= 18; hour++) await SweepAsync(At(17, hour));
        await SweepAsync(At(19, 18));
        _emails.Should().HaveCount(1);

        await SweepAsync(At(20, 7));
        _emails.Should().HaveCount(2);
        _emails.Last().Subject.Should().Be("Your Solo month has ended");
        (await LoadAsync(studioId)).CashNoticeAt.Should().Be(At(20, 7), "the seven days start here, not with the email before");
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.Where(n => n.StudioId == studioId).OrderBy(n => n.SentAt).Select(n => n.Kind).ToListAsync())
            .Should().Equal(null, NotificationKinds.CashPlanEnded);
    }

    [Fact]
    public async Task The_next_month_gets_its_own_email_before_the_end()
    {
        Guid studioId = await SeedAsync(s => s.CashEndsSoonFor = End);
        DateTime nextEnd = End.AddMonths(1);
        await ChangeAsync(studioId, s => s.CurrentPeriodEnd = nextEnd); // the payment

        await SweepAsync(At(18, 7));
        _emails.Should().BeEmpty();
        await SweepAsync(nextEnd.Date.AddDays(-1).AddHours(7));

        _emails.Should().ContainSingle().Which.Subject.Should().Be("Your Solo month ends on 19 February 2027");
        (await LoadAsync(studioId)).CashEndsSoonFor.Should().Be(nextEnd);
    }

    // The real recording of a payment, five weeks late: the month it pays for ends two days later.
    [Fact]
    public async Task A_payment_that_came_very_late_is_not_answered_with_another_request()
    {
        DateTime oldEnd = At(20, 9).AddDays(2).AddMonths(-1);
        Guid studioId = await SeedAsync(s => s.CurrentPeriodEnd = oldEnd);
        Subscription before = await LoadAsync(studioId);
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            await new ActivateSubscriptionManuallyHandler(
                    db, BillingDetailsTestData.Protector(), new TestClock(At(20, 9)), NullLogger<ActivateSubscriptionManuallyHandler>.Instance)
                .Handle(new ActivateSubscriptionManuallyCommand(
                    studioId, before.PlanId!.Value, null, BillingDetailsTestData.NiptRequest(), "Cash", oldEnd), CancellationToken.None);
        }
        (await LoadAsync(studioId)).CurrentPeriodEnd.Should().Be(oldEnd.AddMonths(1)).And.Be(At(22, 9));

        await SweepAsync(At(20, 10));
        await SweepAsync(At(22, 8));
        _emails.Should().BeEmpty();

        await SweepAsync(At(22, 10)); // the month is over: now the ordinary rule
        _emails.Should().ContainSingle().Which.Subject.Should().Be("Your Solo month has ended");
    }

    // HttpClient reports a time limit as a TaskCanceledException, which looks like the app stopping.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_email_before_the_end_is_tried_every_hour_until_the_month_is_over(bool noAnswerInTime)
    {
        if (noAnswerInTime) _emailFault = new TaskCanceledException("the mail service didn't answer in time");
        Guid studioId = await SeedAsync();
        _emailsFail = true;
        await SweepAsync(At(17, 7));
        (await LoadAsync(studioId)).CashEndsSoonFor.Should().BeNull();
        Log().Last().Should().Contain("1 paid month(s) due an email before the end").And.Contain("(0 email(s) sent, 1 failed, 0 moved)");

        _emailsFail = false;
        await SweepAsync(At(17, 8));
        await SweepAsync(At(17, 9));
        _emails.Should().ContainSingle();

        // Another studio's never went out. After the end only the email that the month ended does.
        _emails.Clear();
        Guid late = await SeedAsync();
        _emailsFail = true;
        await SweepAsync(At(19, 18));
        _emailsFail = false;
        await ChangeAsync(studioId, s => s.CurrentPeriodEnd = End.AddMonths(1));
        await SweepAsync(At(20, 7));
        _emails.Should().ContainSingle().Which.Subject.Should().Be("Your Solo month has ended");
        (await LoadAsync(late)).CashEndsSoonFor.Should().BeNull();
    }

    [Fact]
    public async Task Plans_that_do_not_go_on_or_are_excluded_get_no_email_before_the_end()
    {
        Dictionary<string, Guid> studios = new()
        {
            ["excluded"] = await SeedAsync(s => s.DunningExcludedManually = true),
            ["cancelled"] = await SeedAsync(s => s.CancelAtPeriodEnd = true),
            ["suspended"] = await SeedAsync(studioActive: false),
            ["on POK"] = await SeedAsync(s => s.PokSubscriptionId = $"pok-{Guid.NewGuid():N}"),
            ["charge open"] = await SeedAsync(),
            ["on Free"] = await SeedAsync(s => s.BilledUnitAmount = 0m),
        };
        await OpenPeriodEndChargeAsync(studios["charge open"]);

        await SweepAsync(At(17, 7));

        _emails.Should().BeEmpty();
        foreach ((string name, Guid id) in studios) (await LoadAsync(id)).CashEndsSoonFor.Should().BeNull(name);
        Log().Last().Should().Contain("0 paid month(s) due an email before the end");
    }

    [Fact]
    public async Task Report_only_counts_the_email_before_the_end_and_sends_nothing()
    {
        Guid studioId = await SeedAsync();
        await SweepAsync(At(17, 7), mode: null);
        _emails.Should().BeEmpty();
        (await LoadAsync(studioId)).CashEndsSoonFor.Should().BeNull();
        Log().Should().ContainSingle().Which.Should().Contain("1 paid month(s) due an email before the end").And.EndWith("nothing changed (report-only)");
    }

    // ── What the rule leaves alone ─────────────────────────────────────────────

    [Fact]
    public async Task Plans_the_rule_does_not_cover_get_no_email_and_stay()
    {
        Dictionary<string, Guid> studios = new()
        {
            ["excluded"] = await SeedAsync(s => s.DunningExcludedManually = true),
            ["suspended"] = await SeedAsync(studioActive: false),
            ["on POK"] = await SeedAsync(s => s.PokSubscriptionId = $"pok-{Guid.NewGuid():N}"),
            ["paid"] = await SeedAsync(s => s.CurrentPeriodEnd = At(31, 0)),
            ["charge open"] = await SeedAsync(),
            ["on Free"] = await SeedAsync(s => s.BilledUnitAmount = 0m),
        };
        await OpenPeriodEndChargeAsync(studios["charge open"]);
        Dictionary<string, Subscription> before = [];
        foreach ((string name, Guid id) in studios) before[name] = await LoadAsync(id);

        await SweepAsync(At(20, 7));
        await SweepAsync(At(23, 7));
        await SweepAsync(At(27, 18));

        _emails.Should().BeEmpty();
        foreach ((string name, Guid id) in studios)
            (await LoadAsync(id)).Should().BeEquivalentTo(before[name], o => o.Excluding(s => s.Studio).Excluding(s => s.Plan), name);
        Log().Last().Should().Contain("0 unpaid cash plan(s) and 1 excluded, due now 0 first email(s), 0 reminder(s), 0 move(s) to Free");
    }

    [Fact]
    public async Task Excluding_a_plan_on_its_way_stops_the_emails_and_the_move()
    {
        Guid studioId = await SeedAsync();
        await SweepAsync(At(20, 7));
        await ChangeAsync(studioId, s => s.DunningExcludedManually = true);

        await SweepAsync(At(23, 7));
        await SweepAsync(At(27, 18));
        await SweepAsync(At(28, 7));

        _emails.Should().ContainSingle();
        (await LoadAsync(studioId)).PlanId.Should().NotBe(_freePlanId);
    }

    [Fact]
    public async Task Report_only_counts_and_writes_nothing()
    {
        Guid first = await SeedAsync();
        Guid last = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });

        await SweepAsync(At(27, 18), mode: null);

        _emails.Should().BeEmpty();
        (await LoadAsync(first)).CashNoticeFor.Should().BeNull();
        (await LoadAsync(last)).PlanId.Should().NotBe(_freePlanId);
        Log().Should().ContainSingle().Which.Should().EndWith(
            "2 unpaid cash plan(s) and 0 excluded, due now 1 first email(s), 0 reminder(s), 1 move(s) to Free " +
            "(0 email(s) sent, 0 failed, 0 moved); nothing changed (report-only)");
    }

    // ── Emails that fail, and runs that die ────────────────────────────────────

    [Fact]
    public async Task A_first_email_that_fails_is_tried_every_hour_and_the_days_start_when_it_goes_out()
    {
        Guid studioId = await SeedAsync();
        _emailsFail = true;
        await SweepAsync(At(20, 7));
        await SweepAsync(At(20, 8));
        Subscription untold = await LoadAsync(studioId);
        (untold.CashNoticeFor, untold.CashNoticeAt, untold.CashReminderFor).Should().Be((null, null, null));
        Log().Last().Should().Contain("due now 1 first email(s)").And.Contain("(0 email(s) sent, 1 failed, 0 moved)");

        _emailsFail = false;
        await SweepAsync(At(21, 7));

        (await LoadAsync(studioId)).CashNoticeAt.Should().Be(At(21, 7));
        _emails.Should().ContainSingle().Which.Body.Should().Contain("until 28 January 2027");
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.CountAsync(n => !n.IsSuccess && n.Kind == NotificationKinds.CashPlanEnded)).Should().Be(2);
    }

    [Fact]
    public async Task A_reminder_that_fails_is_tried_again_the_next_hour()
    {
        Guid studioId = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });
        _emailsFail = true;
        await SweepAsync(At(23, 7));
        (await LoadAsync(studioId)).CashReminderFor.Should().BeNull();

        _emailsFail = false;
        await SweepAsync(At(23, 8));
        await SweepAsync(At(23, 9));

        _emails.Should().ContainSingle().Which.Subject.Should().Be("Solo ends on 27 January 2027");
        (await LoadAsync(studioId)).CashReminderFor.Should().Be(End);
    }

    [Fact]
    public async Task The_move_stands_when_its_email_fails()
    {
        Guid studioId = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); s.CashReminderFor = End; });
        _emailsFail = true;

        await SweepAsync(At(27, 18));

        (await LoadAsync(studioId)).PlanId.Should().Be(_freePlanId);
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.SingleAsync(n => n.StudioId == studioId)).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task A_run_that_died_while_sending_is_picked_up_an_hour_later()
    {
        // The claim as a run leaves it that never came back from the mail service.
        Guid studioId = await SeedAsync(s => { s.CashNoticeFor = End; s.CashReminderFor = At(20, 7); });

        await SweepAsync(At(20, 7).AddMinutes(59));
        _emails.Should().BeEmpty("the first run may still be sending");

        await SweepAsync(At(20, 8));
        _emails.Should().ContainSingle();
        Subscription told = await LoadAsync(studioId);
        (told.CashNoticeAt, told.CashReminderFor).Should().Be((At(20, 8), null));
    }

    // ── Two at once ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Two_sweeps_at_once_send_each_email_once_and_move_once()
    {
        Guid studioId = await SeedAsync();

        await Task.WhenAll(SweepAsync(At(17, 7)), SweepAsync(At(17, 7)), SweepAsync(At(17, 7)));
        _emails.Should().ContainSingle();
        await Task.WhenAll(SweepAsync(At(20, 7)), SweepAsync(At(20, 7)), SweepAsync(At(20, 7)));
        _emails.Should().HaveCount(2);
        await Task.WhenAll(SweepAsync(At(23, 7)), SweepAsync(At(23, 7)), SweepAsync(At(23, 7)));
        _emails.Should().HaveCount(3);
        await Task.WhenAll(SweepAsync(At(27, 18)), SweepAsync(At(27, 18)), SweepAsync(At(27, 18)));
        _emails.Should().HaveCount(4);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId)).Should().Be(1);
        (await verify.AuditLogEntries.CountAsync(a => a.StudioId == studioId)).Should().Be(1);
    }

    [Theory]
    [InlineData(UnpaidCashStep.EndsSoon)]
    [InlineData(UnpaidCashStep.FirstEmail)]
    [InlineData(UnpaidCashStep.Reminder)]
    [InlineData(UnpaidCashStep.MoveToFree)]
    public async Task A_payment_recorded_after_the_sweep_read_the_row_wins(UnpaidCashStep step)
    {
        Guid studioId = await SeedAsync(s =>
        {
            if (step is UnpaidCashStep.EndsSoon or UnpaidCashStep.FirstEmail) return;
            s.CashNoticeFor = End;
            s.CashNoticeAt = At(20, 7);
        });
        DateTime at = step switch
        {
            UnpaidCashStep.EndsSoon => At(17, 7),
            UnpaidCashStep.FirstEmail => At(20, 7),
            UnpaidCashStep.Reminder => At(23, 7),
            _ => At(27, 18),
        };
        Subscription read = await LoadAsync(studioId);
        if (step != UnpaidCashStep.EndsSoon) UnpaidCashPlan.StepDue(read, at).Should().Be(step);
        await ChangeAsync(studioId, s => s.CurrentPeriodEnd = End.AddMonths(1));

        (await RunStepAsync(read, step, at)).Should().Be(UnpaidCashPlanSteps.StepOutcome.NothingToDo);

        _emails.Should().BeEmpty();
        Subscription paid = await LoadAsync(studioId);
        (paid.PlanId, paid.CurrentPeriodEnd).Should().Be((read.PlanId, End.AddMonths(1)));
    }

    // The payment holds the row lock while the move asks for it: the move waits, then sees the new month.
    [Fact]
    public async Task A_payment_being_recorded_at_the_same_moment_wins_over_the_move()
    {
        Guid studioId = await SeedAsync(s => { s.CashNoticeFor = End; s.CashNoticeAt = At(20, 7); });
        Subscription read = await LoadAsync(studioId);

        await using AppDbContext paying = fixture.CreateDbContext(Guid.Empty);
        Task<UnpaidCashPlanSteps.StepOutcome> move;
        await using (IBookingClaim claim = await paying.ClaimSubscriptionAsync(studioId, CancellationToken.None))
        {
            move = RunStepAsync(read, UnpaidCashStep.MoveToFree, At(27, 18));
            await Task.Delay(400);
            move.IsCompleted.Should().BeFalse("the payment holds the lock");

            Subscription row = await paying.Subscriptions.SingleAsync(s => s.StudioId == studioId);
            row.CurrentPeriodEnd = End.AddMonths(1);
            await paying.SaveChangesAsync();
            await claim.CommitAsync(CancellationToken.None);
        }

        (await move).Should().Be(UnpaidCashPlanSteps.StepOutcome.NothingToDo);
        (await LoadAsync(studioId)).PlanId.Should().Be(read.PlanId);
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync()).Should().Be(0);
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    /// <summary>A sweep's time in January 2027: <paramref name="utcHour"/>:17, an hour later in Tirana.</summary>
    private static DateTime At(int day, int utcHour) => new(2027, 1, day, utcHour, 17, 0, DateTimeKind.Utc);

    private List<string> Log() => _log.Messages(LogLevel.Information).ToList();

    private async Task SweepAsync(DateTime at, string? mode = "Apply")
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        TestClock clock = new(at);
        await new SubscriptionLifecycleSweepJob(
            db, clock, Options.Create(new SubscriptionLifecycleSweepOptions { Mode = mode }),
            new TrialExpiryWarningJob(_notifications, db, Substitute.For<IRealtimeNotifier>(), clock, BillingModes.None(),
                NullLogger<TrialExpiryWarningJob>.Instance),
            Steps(db, clock), _log).RunAsync();
    }

    private async Task<UnpaidCashPlanSteps.StepOutcome> RunStepAsync(Subscription read, UnpaidCashStep step, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await Steps(db, new TestClock(at)).RunAsync(read, step, CancellationToken.None);
    }

    /// <summary>With the real plan limits: what stops on Free is read for a studio while the job has no tenant.</summary>
    private UnpaidCashPlanSteps Steps(AppDbContext db, TimeProvider clock)
    {
        IDistributedCache cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
        PlanLimitService limits = new(db, new CurrentTenantService(), cache,
            new SmsAllowance(db, _notifications, cache, clock, NullLogger<SmsAllowance>.Instance), NullLogger<PlanLimitService>.Instance);
        return new UnpaidCashPlanSteps(db, _notifications, limits, BillingModes.None(), clock, NullLogger<UnpaidCashPlanSteps>.Instance);
    }

    private async Task<Subscription> LoadAsync(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.Subscriptions.AsNoTracking().Include(s => s.Studio).Include(s => s.Plan)
            .SingleAsync(s => s.StudioId == studioId);
    }

    private async Task SetFreeArtistSeatsAsync(int? seats)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.Plans.Where(p => p.Id == _freePlanId).ExecuteUpdateAsync(set => set.SetProperty(p => p.MaxArtists, seats));
    }

    private async Task ChangeAsync(Guid studioId, Action<Subscription> change)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        change(await db.Subscriptions.SingleAsync(s => s.StudioId == studioId));
        await db.SaveChangesAsync();
    }

    private async Task OpenPeriodEndChargeAsync(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Subscription subscription = await db.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        PokSubscriptionPlan pokPlan = new()
        {
            PlanId = subscription.PlanId!.Value,
            PokMerchantId = "merchant-1",
            PokPlanId = $"plan-{Guid.NewGuid():N}",
            Currency = "EUR",
            Amount = 20m,
        };
        db.PokSubscriptionPlans.Add(pokPlan);
        db.PokPeriodEndCharges.Add(new PokPeriodEndCharge
        {
            SubscriptionId = subscription.Id,
            StudioId = studioId,
            Status = PokPeriodEndChargeStatus.Scheduled,
            PokMerchantId = "merchant-1",
            SourcePokSubscriptionId = $"pok-{Guid.NewGuid():N}",
            PokSubscriptionPlanId = pokPlan.Id,
            Amount = 20m,
            Currency = "EUR",
            DueAt = End,
            CreatedAt = End.AddDays(-5),
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A studio on "Solo", paid by hand through <see cref="End"/>, unless a test changes that.</summary>
    private async Task<Guid> SeedAsync(Action<Subscription>? change = null, bool studioActive = true)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = "Solo" };
        plan.Prices.Add(new PlanPrice { PlanId = plan.Id, Interval = BillingInterval.Monthly, Price = 20m });
        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"uc-{Guid.NewGuid():N}"[..20],
            City = "Tirane",
            OwnerEmail = "owner@studio.test",
            Timezone = "Europe/Tirane",
            IsActive = studioActive,
            TrialExpiresAt = End.AddDays(-60),
        };
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = End,
            GracePeriodEnd = End.AddDays(-50),
            BilledUnitAmount = 20m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
        };
        change?.Invoke(subscription);
        db.Plans.Add(plan);
        db.Studios.Add(studio);
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return studio.Id;
    }
}
