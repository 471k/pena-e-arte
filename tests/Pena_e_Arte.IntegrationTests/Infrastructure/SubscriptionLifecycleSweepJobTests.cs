using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// Its own database (a separate collection), because the sweep reads every Subscription row: in the shared
/// "Database" collection its counts would depend on what other test classes left behind, and Apply would move
/// their rows. Each test empties the subscription tables first, so counts are exact.
///
/// W9 (9 Dec 2026): one outcome only. A trial that ends moves to Free, and so does a row already in GracePeriod when
/// its grace end passes; the Stripe-mode outcomes (trial to GracePeriod, grace to Cancelled) are gone.
///
/// "Day N" is N days after a registration made 10 days before the test starts (base = real now = day 10), so the
/// original trial ends on day 14 and grace on day 21. ExtendTrialHandler reads the real clock, so the base must be
/// real now; the jobs take a TestClock moved forward from it.
/// </summary>
[CollectionDefinition("SubscriptionSweepDatabase")]
public class SubscriptionSweepDatabaseCollection : ICollectionFixture<DatabaseFixture> { }

[Collection("SubscriptionSweepDatabase")]
public class SubscriptionLifecycleSweepJobTests(DatabaseFixture fixture) : IAsyncLifetime
{
    private readonly DateTime _day10 = DateTime.UtcNow;
    private readonly ListLogger<SubscriptionLifecycleSweepJob> _sweepLogger = new();
    private readonly ListLogger<TrialExpiryJob> _trialLogger = new();
    private readonly ListLogger<GracePeriodEndJob> _graceLogger = new();
    private readonly ListLogger<TrialExpiryWarningJob> _warningLogger = new();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();

    private DateTime Day(int n) => _day10.AddDays(n - 10);

    // Rule 6 (UnpaidCashPlanSweepTests), with nothing to do.
    private const string NoUnpaidCashPlan =
        "0 paid month(s) due an email before the end, 0 unpaid cash plan(s) and 0 excluded, due now 0 first email(s), 0 reminder(s), 0 move(s) to Free " +
        "(0 email(s) sent, 0 failed, 0 moved); ";

    public async Task InitializeAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.SubscriptionRevenueEvents.ExecuteDeleteAsync();
        await db.SubscriptionRefunds.ExecuteDeleteAsync();
        await db.SubscriptionInvoicePayments.ExecuteDeleteAsync();
        await db.Subscriptions.ExecuteDeleteAsync();
        _freePlanId = await FreePlanSeed.EnsureAsync(fixture);
    }

    private Guid _freePlanId;

    public Task DisposeAsync() => Task.CompletedTask;

    // ── Decision (b): the old one-shot jobs skip a date that moved ─────────────

    [Fact]
    public async Task ExtendOnDay10_OldJobsFireOnDays14And21_BothSkipAndStatusStaysTrialing()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));
        await ExtendAsync(studioId, days: 30); // trial end day 44, grace end day 51

        await RunTrialExpiryJobAsync(studioId, Day(14).AddMinutes(1));
        await RunGracePeriodEndJobAsync(studioId, Day(21).AddMinutes(1));

        Subscription sub = await LoadAsync(studioId);
        sub.Status.Should().Be(SubscriptionStatus.Trialing);
        sub.TrialExpiresAt.Should().BeCloseTo(Day(44), TimeSpan.FromSeconds(5));
        _trialLogger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().StartWith($"TrialExpiryJob {studioId}: skipped, trial end moved to ");
        _graceLogger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Be($"GracePeriodEndJob {studioId}: skipped, status is Trialing");
    }

    [Fact]
    public async Task ExtendByThreeDays_SweepMovesToFreeOnDay17_OldGraceJobOnDay21Skips_NothingFollowsOnDay24()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));
        await ExtendAsync(studioId, days: 3); // trial end day 17, grace end day 24

        await RunTrialExpiryJobAsync(studioId, Day(14).AddMinutes(1));
        (await LoadAsync(studioId)).Status.Should().Be(SubscriptionStatus.Trialing);
        await RunSweepAsync("Apply", Day(17).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);

        await RunGracePeriodEndJobAsync(studioId, Day(21).AddMinutes(1));
        _graceLogger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().Be($"GracePeriodEndJob {studioId}: skipped, status is Active");

        await RunSweepAsync("Apply", Day(24).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);
    }

    // ── Decision (c): the sweep moves rows by date ─────────────────────────────

    [Fact]
    public async Task Apply_ExtendedTrial_MovesToFreeAtNewEnd_NoChurn_AndNothingAtTheGraceEnd()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));
        await ExtendAsync(studioId, days: 30); // trial end day 44, grace end day 51

        await RunSweepAsync("Apply", Day(44).AddMinutes(-1));
        (await LoadAsync(studioId)).Status.Should().Be(SubscriptionStatus.Trialing);

        await RunSweepAsync("Apply", Day(44).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);
        _sweepLogger.Messages(LogLevel.Information).Should().Contain(
            $"SubscriptionLifecycleSweepJob {studioId}: trial end passed, moved to Free");

        await RunSweepAsync("Apply", Day(51).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId)).Should().Be(0); // it never paid
    }

    // Rule 2: no new grace period starts, but a row already in GracePeriod ends on Free, with churn only if it had paid.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Apply_GracePeriodPastItsEnd_MovesToFree_ChurnOnlyWhenPaid(bool paid)
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.GracePeriod, trialEnd: Day(2), graceEnd: Day(9),
            billedUnitAmount: 59m, withPaidInvoice: paid);

        await RunSweepAsync("Apply", Day(9).AddMinutes(-1));
        (await LoadAsync(studioId)).Status.Should().Be(SubscriptionStatus.GracePeriod);

        await RunSweepAsync("Apply", Day(9).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        List<SubscriptionRevenueEvent> events =
            await verify.SubscriptionRevenueEvents.Where(e => e.StudioId == studioId).ToListAsync();
        if (paid)
        {
            SubscriptionRevenueEvent churn = events.Should().ContainSingle().Subject;
            churn.Type.Should().Be(RevenueEventType.Churn);
            churn.MrrBefore.Should().Be(59m);
            churn.MrrAfter.Should().Be(0m);
            churn.Source.Should().Be(nameof(SubscriptionLifecycleSweepJob));
        }
        else
        {
            events.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task Apply_GracePeriodStudioExtendedByAdmin_MovedToFreeWhenItsNewTrialEndPasses()
    {
        // Trial ended two days ago, grace runs five more days; the admin extends by 10 days from now.
        Guid studioId = await SeedAsync(SubscriptionStatus.GracePeriod, trialEnd: Day(8), graceEnd: Day(15));
        await ExtendAsync(studioId, days: 10); // back to Trialing, trial end day 20, grace end day 27, no job scheduled

        await RunSweepAsync("Apply", Day(15).AddMinutes(1)); // the old grace end means nothing now
        (await LoadAsync(studioId)).Status.Should().Be(SubscriptionStatus.Trialing);

        await RunSweepAsync("Apply", Day(20).AddMinutes(1));
        await ShouldBeOnFreeAsync(studioId);
    }

    [Fact]
    public async Task Apply_StaleTrialsAJobNeverReached_MoveToFree_WhateverTheirGraceDate()
    {
        Guid trialPast = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(8), graceEnd: Day(15));
        Guid bothPast = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(0), graceEnd: Day(7));

        await RunSweepAsync("Apply", Day(10));

        await ShouldBeOnFreeAsync(trialPast);
        await ShouldBeOnFreeAsync(bothPast); // never Cancelled: a trial does not pass through a grace period any more
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("ReportOnly")]
    [InlineData("Apply")]
    public async Task TrialingWithNoTrialEnd_IsNeverChanged_AndIsCounted(string mode)
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: null, graceEnd: Day(5)); // grace end past too

        await RunSweepAsync(mode, Day(10));

        (await LoadAsync(studioId)).Status.Should().Be(SubscriptionStatus.Trialing);
        _sweepLogger.Messages(LogLevel.Information).Should().ContainSingle().Which.Should().Contain(
            "0 trial(s) past end (active studio 0, inactive 0), " +
            "0 grace period(s) past end (active studio 0, inactive 0), " +
            "1 trialing with no trial end, left alone (active studio 1, inactive 0), " +
            "0 cancelled cash plan(s) past period end (active studio 0, inactive 0), 0 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan + "nothing to change");
    }

    // ── Report-only (the default) ──────────────────────────────────────────────

    [Fact]
    public async Task ReportOnly_ChangesNoRow_LogsOneLineWithCountsSplitByIsActive()
    {
        Guid trialPastActive = await SeedAsync(SubscriptionStatus.Trialing, Day(9), Day(16));
        Guid trialPastInactive = await SeedAsync(SubscriptionStatus.Trialing, Day(9), Day(16), isActive: false);
        Guid bothPastInactive = await SeedAsync(SubscriptionStatus.Trialing, Day(1), Day(8), isActive: false);
        Guid gracePastActive = await SeedAsync(SubscriptionStatus.GracePeriod, Day(2), Day(9));
        Guid nullInactive = await SeedAsync(SubscriptionStatus.Trialing, null, Day(30), isActive: false);
        Guid trialFuture = await SeedAsync(SubscriptionStatus.Trialing, Day(12), Day(19));
        Guid active = await SeedAsync(SubscriptionStatus.Active, null, Day(5));

        await RunSweepAsync(mode: null, Day(10));

        (await LoadAsync(trialPastActive)).Status.Should().Be(SubscriptionStatus.Trialing);
        (await LoadAsync(trialPastInactive)).Status.Should().Be(SubscriptionStatus.Trialing);
        (await LoadAsync(bothPastInactive)).Status.Should().Be(SubscriptionStatus.Trialing);
        (await LoadAsync(gracePastActive)).Status.Should().Be(SubscriptionStatus.GracePeriod);
        (await LoadAsync(nullInactive)).Status.Should().Be(SubscriptionStatus.Trialing);
        (await LoadAsync(trialFuture)).Status.Should().Be(SubscriptionStatus.Trialing);
        (await LoadAsync(active)).Status.Should().Be(SubscriptionStatus.Active);

        _sweepLogger.Entries.Should().ContainSingle().Which.Message.Should().Be(
            "SubscriptionLifecycleSweepJob (report-only) scanned 7 subscription(s): " +
            "3 trial(s) past end (active studio 1, inactive 2), " +
            // W9: a trial past both dates counts once, as a trial (it goes straight to Free, no grace period follows).
            "1 grace period(s) past end (active studio 1, inactive 0), " +
            "1 trialing with no trial end, left alone (active studio 0, inactive 1), " +
            "0 cancelled cash plan(s) past period end (active studio 0, inactive 0), " +
            // trialFuture ends exactly 48 hours after Day(10): due its 48-hour warning, which report-only does not send.
            "1 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan +
            "nothing changed (report-only)");
    }

    [Fact]
    public async Task UnknownMode_RunsReportOnly_AndWarnsOnce()
    {
        Guid trialPast = await SeedAsync(SubscriptionStatus.Trialing, Day(9), Day(16));

        await RunSweepAsync("Aply", Day(10));

        (await LoadAsync(trialPast)).Status.Should().Be(SubscriptionStatus.Trialing);
        _sweepLogger.Messages(LogLevel.Warning).Should().ContainSingle()
            .Which.Should().Contain("SubscriptionLifecycleSweep:Mode is 'Aply'");
        _sweepLogger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().StartWith("SubscriptionLifecycleSweepJob (report-only)");
    }

    // ── Idempotence ────────────────────────────────────────────────────────────

    [Fact]
    public async Task Apply_SecondRunOnTheSameData_ChangesNothingAndSaysSo()
    {
        Guid trialPast = await SeedAsync(SubscriptionStatus.Trialing, Day(9), Day(16));
        Guid gracePast = await SeedAsync(SubscriptionStatus.GracePeriod, Day(2), Day(9),
            billedUnitAmount: 59m, withPaidInvoice: true);

        await RunSweepAsync("Apply", Day(10));
        _sweepLogger.Messages(LogLevel.Information).Last().Should().EndWith("moved, 1 churn row(s) recorded");

        await RunSweepAsync("Apply", Day(10).AddMinutes(5));

        await ShouldBeOnFreeAsync(trialPast);
        await ShouldBeOnFreeAsync(gracePast);
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync()).Should().Be(1);
        _sweepLogger.Messages(LogLevel.Information).Last().Should().Be(
            "SubscriptionLifecycleSweepJob (apply) scanned 2 subscription(s): " +
            "0 trial(s) past end (active studio 0, inactive 0), " +
            "0 grace period(s) past end (active studio 0, inactive 0), " +
            "0 trialing with no trial end, left alone (active studio 0, inactive 0), " +
            "0 cancelled cash plan(s) past period end (active studio 0, inactive 0), 0 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan + "nothing to change");
    }

    // ── W5: a cancelled cash/transfer plan moves to Free at its period end ─────

    [Fact]
    public async Task Apply_CancelledCashPlan_StaysUntilItsPeriodEnd_ThenMovesToFree_WithOneChurnRow()
    {
        Guid freePlanId = _freePlanId;
        Guid studioId = await SeedCashAsync(periodEnd: Day(20), cancelAtPeriodEnd: true);

        await RunSweepAsync("Apply", Day(20).AddMinutes(-1));
        Subscription before = await LoadAsync(studioId);
        before.Status.Should().Be(SubscriptionStatus.Active);
        before.CancelAtPeriodEnd.Should().BeTrue();
        before.PlanId.Should().NotBe(freePlanId);

        await RunSweepAsync("Apply", Day(20).AddMinutes(1));
        Subscription after = await LoadAsync(studioId);
        after.PlanId.Should().Be(freePlanId);
        after.Status.Should().Be(SubscriptionStatus.Active);
        after.CancelAtPeriodEnd.Should().BeFalse();
        after.BilledUnitAmount.Should().Be(0m);
        after.CurrentPeriodEnd.Should().BeAfter(Day(20).AddYears(40)); // Free never expires

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        SubscriptionRevenueEvent churn = (await verify.SubscriptionRevenueEvents
            .Where(e => e.StudioId == studioId).ToListAsync()).Should().ContainSingle().Subject;
        churn.Type.Should().Be(RevenueEventType.Churn);
        churn.MrrBefore.Should().Be(59m);
        churn.MrrAfter.Should().Be(0m);
        churn.Source.Should().Be(nameof(SubscriptionLifecycleSweepJob));
        _sweepLogger.Messages(LogLevel.Information).Should().Contain(
            $"SubscriptionLifecycleSweepJob {studioId}: cancelled cash plan reached its period end, moved to Free, churn recorded");
        _sweepLogger.Messages(LogLevel.Information).Last().Should().EndWith("moved, 1 churn row(s) recorded");
    }

    [Fact]
    public async Task Apply_CancelledCashPlan_SecondRun_ChangesNothing_NoSecondChurnRow()
    {
        await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedCashAsync(periodEnd: Day(9), cancelAtPeriodEnd: true);

        await RunSweepAsync("Apply", Day(10));
        await RunSweepAsync("Apply", Day(10).AddMinutes(5));

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId)).Should().Be(1);
        _sweepLogger.Messages(LogLevel.Information).Last().Should().EndWith(
            "0 cancelled cash plan(s) past period end (active studio 0, inactive 0), 0 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan + "nothing to change");
    }

    // Rule 4 leaves them alone. The one nobody cancelled is rule 6's (UnpaidCashPlanSweepTests): it stays seven days.
    [Fact]
    public async Task Apply_CashPlansTheRuleDoesNotCover_AreLeftAlone()
    {
        await FreePlanSeed.EnsureAsync(fixture);
        Guid notCancelled = await SeedCashAsync(periodEnd: Day(9), cancelAtPeriodEnd: false);
        Guid pokBilled = await SeedCashAsync(periodEnd: Day(9), cancelAtPeriodEnd: true, pokId: "pok_w5");
        Guid billedZero = await SeedCashAsync(periodEnd: Day(9), cancelAtPeriodEnd: true, billed: 0m);

        await RunSweepAsync("Apply", Day(10));

        foreach (Guid id in new[] { notCancelled, pokBilled, billedZero })
        {
            Subscription sub = await LoadAsync(id);
            sub.Status.Should().Be(SubscriptionStatus.Active);
            sub.CurrentPeriodEnd.Should().BeCloseTo(Day(9), TimeSpan.FromSeconds(5));
        }
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Apply_CancelledCashPlanReactivatedByTheAdmin_IsLeftAloneAfterTheNewPeriodEnd()
    {
        // W5 + review: owner cancels, pays again, admin re-activates; the new paid period must not end on Free.
        await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedCashAsync(periodEnd: Day(20), cancelAtPeriodEnd: true);
        Subscription before = await LoadAsync(studioId);
        Guid planId = before.PlanId!.Value;
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            await new ActivateSubscriptionManuallyHandler(db, BillingDetailsTestData.Protector(), TimeProvider.System, NullLogger<ActivateSubscriptionManuallyHandler>.Instance)
                .Handle(new ActivateSubscriptionManuallyCommand(studioId, planId, null, BillingDetailsTestData.NiptRequest(), "BankTransfer", before.CurrentPeriodEnd), CancellationToken.None);
        }
        DateTime newPeriodEnd = (await LoadAsync(studioId)).CurrentPeriodEnd;

        await RunSweepAsync("Apply", newPeriodEnd.AddMinutes(1));

        Subscription sub = await LoadAsync(studioId);
        sub.PlanId.Should().Be(planId);
        sub.CancelAtPeriodEnd.Should().BeFalse();
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId && e.Type == RevenueEventType.Churn))
            .Should().Be(0);
    }

    [Fact]
    public async Task ReportOnly_CancelledCashPlanPastItsEnd_IsCounted_NotMoved()
    {
        Guid studioId = await SeedCashAsync(periodEnd: Day(9), cancelAtPeriodEnd: true, isActive: false);

        await RunSweepAsync(mode: null, Day(10));

        Subscription sub = await LoadAsync(studioId);
        sub.CancelAtPeriodEnd.Should().BeTrue();
        sub.BilledUnitAmount.Should().Be(59m);
        _sweepLogger.Messages(LogLevel.Information).Should().ContainSingle().Which.Should().EndWith(
            "1 cancelled cash plan(s) past period end (active studio 0, inactive 1), 0 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan + "nothing changed (report-only)");
    }

    // ── Fix 1 (10 Dec 2026): one grace-period end, one churn row, whichever writer wins ───────────────────────

    // The sweep read the row while it was still in GracePeriod; the old one-shot job then ended it; the sweep acts on
    // its stale copy two minutes later. Two minutes is past the ledger's 60-second same-movement window, so PB8's key
    // alone would write a second churn row here (it follows the first one). Under the row lock the sweep re-reads the
    // row, sees it on Free, and writes nothing.
    [Fact]
    public async Task GraceJobEndsTheGracePeriod_ASweepActingOnItsEarlierRead_WritesNoSecondChurn()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.GracePeriod, trialEnd: Day(2), graceEnd: Day(9),
            billedUnitAmount: 59m, withPaidInvoice: true);
        await using AppDbContext sweepContext = fixture.CreateDbContext(Guid.Empty);
        Subscription readBySweep = await sweepContext.Subscriptions.SingleAsync(s => s.StudioId == studioId);

        await RunGracePeriodEndJobAsync(studioId, Day(9).AddMinutes(1));
        GracePeriodEndJob.GraceEndOutcome sweepResult = await GracePeriodEndJob.EndGracePeriodAsync(
            sweepContext, readBySweep, nameof(SubscriptionLifecycleSweepJob), new TestClock(Day(9).AddMinutes(3)),
            CancellationToken.None);

        sweepResult.Should().Be(GracePeriodEndJob.GraceEndOutcome.AlreadyMoved);
        await ShouldBeOnFreeAsync(studioId);
        SubscriptionRevenueEvent churn = (await ChurnRowsAsync(studioId)).Should().ContainSingle().Subject;
        churn.Source.Should().Be(nameof(GracePeriodEndJob));
        churn.MrrBefore.Should().Be(59m);
    }

    // The other order: the sweep wins, and the old job acts on a read it made before the sweep committed.
    [Fact]
    public async Task SweepEndsTheGracePeriod_AGraceJobActingOnItsEarlierRead_WritesNoSecondChurn()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.GracePeriod, trialEnd: Day(2), graceEnd: Day(9),
            billedUnitAmount: 59m, withPaidInvoice: true);
        await using AppDbContext jobContext = fixture.CreateDbContext(Guid.Empty);
        Subscription readByJob = await jobContext.Subscriptions.SingleAsync(s => s.StudioId == studioId);

        await RunSweepAsync("Apply", Day(9).AddMinutes(1));
        GracePeriodEndJob.GraceEndOutcome jobResult = await GracePeriodEndJob.EndGracePeriodAsync(
            jobContext, readByJob, nameof(GracePeriodEndJob), new TestClock(Day(9).AddMinutes(3)), CancellationToken.None);

        jobResult.Should().Be(GracePeriodEndJob.GraceEndOutcome.AlreadyMoved);
        await ShouldBeOnFreeAsync(studioId);
        (await ChurnRowsAsync(studioId)).Should().ContainSingle().Which.Source.Should().Be(nameof(SubscriptionLifecycleSweepJob));
    }

    // Both at the same moment, for real: the job and the sweep run concurrently on separate connections.
    [Fact]
    public async Task GraceJobAndSweep_EndingTheSameGracePeriodAtOnce_WriteOneChurnRow()
    {
        for (int round = 0; round < 5; round++)
        {
            Guid studioId = await SeedAsync(SubscriptionStatus.GracePeriod, trialEnd: Day(2), graceEnd: Day(9),
                billedUnitAmount: 59m, withPaidInvoice: true);

            await Task.WhenAll(
                RunGracePeriodEndJobAsync(studioId, Day(9).AddMinutes(1)),
                RunSweepAsync("Apply", Day(9).AddMinutes(1)));

            await ShouldBeOnFreeAsync(studioId);
            (await ChurnRowsAsync(studioId)).Should().ContainSingle($"round {round}");
        }
    }

    // ── Fix 2 (10 Dec 2026): one 48-hour warning for the trial's CURRENT end ─────────────────────────────────

    [Fact]
    public async Task ExtendedTrial_GetsOneWarningForItsNewEnd_48HoursBeforeIt()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));
        await ExtendAsync(studioId, days: 30); // trial end day 44, no job scheduled for it

        await RunWarningJobAsync(studioId, Day(12)); // the job scheduled at registration, for the old end
        await RunSweepAsync("Apply", Day(42).AddHours(-1)); // the new end is 49 hours away: not yet
        WarningEmailsSent().Should().BeEmpty();

        await RunSweepAsync("Apply", Day(42).AddMinutes(17));
        await RunSweepAsync("Apply", Day(42).AddHours(1).AddMinutes(17));
        await RunSweepAsync("Apply", Day(43).AddMinutes(17));

        WarningEmailsSent().Should().ContainSingle().Which.Should().Contain(EndAsWritten(Day(44)));
        Subscription sub = await LoadAsync(studioId);
        sub.TrialWarningSentFor.Should().Be(sub.TrialExpiresAt);
        _sweepLogger.Messages(LogLevel.Information).Should().Contain(
            $"SubscriptionLifecycleSweepJob {studioId}: 48-hour trial warning sent");
    }

    [Fact]
    public async Task NormalTrial_TheScheduledJobWarns_LaterSweepsSendNothingMore()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));

        await RunWarningJobAsync(studioId, Day(12));
        await RunSweepAsync("Apply", Day(12).AddMinutes(17));
        await RunSweepAsync("Apply", Day(13).AddMinutes(17));

        WarningEmailsSent().Should().ContainSingle().Which.Should().Contain(EndAsWritten(Day(14)));
        _sweepLogger.Messages(LogLevel.Information).Last().Should().Contain("0 trial(s) due a 48-hour warning (0 sent)");
    }

    // The scheduled job ran late (after the sweep had already sent): it sees the claim and sends nothing.
    [Fact]
    public async Task NormalTrial_SweepWarnsFirst_TheLateScheduledJobSendsNothing()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));

        await RunSweepAsync("Apply", Day(12).AddMinutes(17));
        await RunWarningJobAsync(studioId, Day(12).AddMinutes(40));

        WarningEmailsSent().Should().ContainSingle();
        _warningLogger.Messages(LogLevel.Information).Should().ContainSingle().Which.Should()
            .StartWith($"TrialExpiryWarningJob {studioId}: skipped, already warned for trial end ");
    }

    // Warned for the old end, then extended by one day while inside the window: the new end is already less than
    // 48 hours away, so it gets its own warning at the next sweep, and only one.
    [Fact]
    public async Task TrialExtendedInsideTheWindow_GetsAWarningForTheNewEnd_AtTheNextSweep()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(11), graceEnd: Day(18));
        await RunWarningJobAsync(studioId, Day(9)); // 48 hours before the end set at sign-up
        await ExtendAsync(studioId, days: 1); // trial end day 12, 48 hours from now at most

        await RunSweepAsync("Apply", Day(10).AddMinutes(17));
        await RunSweepAsync("Apply", Day(10).AddHours(1).AddMinutes(17));

        List<string> sent = WarningEmailsSent();
        sent.Should().HaveCount(2);
        sent[0].Should().Contain(EndAsWritten(Day(11)));
        sent[1].Should().Contain(EndAsWritten(Day(12)));
    }

    // RUN8 Phase 12: a failed send releases its claim, so the next hourly sweep tries again; one success, then nothing.
    [Fact]
    public async Task WarningSendFailsOnce_TheNextSweepSendsIt_ThenNothingMore()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));
        _notifications.SendEmailAsync(Arg.Any<string>(), "Your TattooOS trial expires in 48 hours", Arg.Any<string>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => throw new InvalidOperationException("SMTP down"), _ => Task.CompletedTask);

        await RunWarningJobAsync(studioId, Day(12)); // fails
        (await LoadAsync(studioId)).TrialWarningSentFor.Should().BeNull("the failed send gave its claim back");

        await RunSweepAsync("Apply", Day(12).AddMinutes(17)); // sends
        await RunSweepAsync("Apply", Day(12).AddHours(1).AddMinutes(17));
        await RunSweepAsync("Apply", Day(13).AddMinutes(17));

        WarningEmailsSent().Should().HaveCount(2, "one failed attempt, then one email that went out");
        Subscription sub = await LoadAsync(studioId);
        sub.TrialWarningSentFor.Should().Be(sub.TrialExpiresAt);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<bool> logs = await db.NotificationLogs.IgnoreQueryFilters()
            .Where(n => n.StudioId == studioId && n.Subject == "Your TattooOS trial expires in 48 hours")
            .OrderBy(n => n.CreatedAt).Select(n => n.IsSuccess).ToListAsync();
        logs.Should().Equal(false, true);
    }

    [Fact]
    public async Task WarningSendSucceeds_NeverASecond_AndAMovedEndIsWarnedOnce()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(14), graceEnd: Day(21));

        await RunWarningJobAsync(studioId, Day(12));
        await RunSweepAsync("Apply", Day(12).AddMinutes(17));
        await RunSweepAsync("Apply", Day(13).AddMinutes(17));
        WarningEmailsSent().Should().ContainSingle();

        await ExtendAsync(studioId, days: 30); // trial end day 44
        await RunSweepAsync("Apply", Day(42).AddMinutes(17));
        await RunSweepAsync("Apply", Day(43).AddMinutes(17));

        List<string> sent = WarningEmailsSent();
        sent.Should().HaveCount(2);
        sent[1].Should().Contain(EndAsWritten(Day(44)));
    }

    [Fact]
    public async Task NoWarning_ForAStudioThatIsNoLongerTrialing()
    {
        // A trial end inside the window left on each row, to be sure only the status keeps them out.
        foreach (SubscriptionStatus status in new[]
            { SubscriptionStatus.Active, SubscriptionStatus.Cancelled, SubscriptionStatus.PastDue, SubscriptionStatus.GracePeriod })
            await SeedAsync(status, trialEnd: Day(11), graceEnd: Day(18));

        await RunSweepAsync("Apply", Day(10));

        WarningEmailsSent().Should().BeEmpty();
        _sweepLogger.Messages(LogLevel.Information).Last().Should().Contain("0 trial(s) due a 48-hour warning (0 sent)");
    }

    [Fact]
    public async Task ReportOnly_CountsTheTrialDueAWarning_SendsNothing()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(11), graceEnd: Day(18));

        await RunSweepAsync(mode: null, Day(10));

        WarningEmailsSent().Should().BeEmpty();
        (await LoadAsync(studioId)).TrialWarningSentFor.Should().BeNull();
        _sweepLogger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().EndWith("1 trial(s) due a 48-hour warning (0 sent), " + NoUnpaidCashPlan + "nothing changed (report-only)");
    }

    // Two pods: two sweeps and the scheduled job at the same moment send one warning between them.
    [Fact]
    public async Task TwoSweepsAndTheScheduledJob_AtOnce_SendOneWarning()
    {
        Guid studioId = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(12), graceEnd: Day(19));

        await Task.WhenAll(
            RunSweepAsync("Apply", Day(10).AddMinutes(1)),
            RunSweepAsync("Apply", Day(10).AddMinutes(1)),
            RunWarningJobAsync(studioId, Day(10).AddMinutes(1)));

        WarningEmailsSent().Should().ContainSingle();
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.CountAsync(n => n.Subject == "Your TattooOS trial expires in 48 hours"))
            .Should().Be(1);
    }

    // The migration's backfill: a trial whose warning went out for its CURRENT end before the marker existed is
    // marked, so the first sweep after deploy does not send it again; a trial extended since its warning is not, so
    // it gets one for the new end.
    [Fact]
    public async Task MigrationBackfill_MarksOnlyTrialsAlreadyWarnedForTheirCurrentEnd()
    {
        Guid warned = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(11), graceEnd: Day(18));
        Guid extended = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(11), graceEnd: Day(18));
        Guid neverWarned = await SeedAsync(SubscriptionStatus.Trialing, trialEnd: Day(11), graceEnd: Day(18));
        await AddLegacyWarningLogAsync(warned, sentAt: Day(9)); // 48 hours before its end
        await AddLegacyWarningLogAsync(extended, sentAt: Day(8)); // 48 hours before the end it had before a 1-day extension

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await db.Database.ExecuteSqlRawAsync(
                Pena_e_Arte.Infrastructure.Migrations.AddSubscriptionTrialWarningSentFor.BackfillSql);

        (await LoadAsync(warned)).TrialWarningSentFor.Should().Be((await LoadAsync(warned)).TrialExpiresAt);
        (await LoadAsync(extended)).TrialWarningSentFor.Should().BeNull();
        (await LoadAsync(neverWarned)).TrialWarningSentFor.Should().BeNull();

        await RunSweepAsync("Apply", Day(10));
        WarningEmailsSent().Should().HaveCount(2); // extended and neverWarned; warned is not warned again
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private async Task AddLegacyWarningLogAsync(Guid studioId, DateTime sentAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studioId,
            RecipientId = studioId,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = "Your TattooOS trial expires in 48 hours",
            Body = "<p>legacy</p>",
            SentAt = sentAt,
            IsSuccess = true,
        });
        await db.SaveChangesAsync();
    }

    private async Task<List<SubscriptionRevenueEvent>> ChurnRowsAsync(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => e.StudioId == studioId && e.Type == RevenueEventType.Churn).ToListAsync();
    }

    private async Task RunSweepAsync(string? mode, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        TestClock clock = new(at);
        SubscriptionLifecycleSweepJob sweep = new(db, clock,
            Options.Create(new SubscriptionLifecycleSweepOptions { Mode = mode }), CreateWarningJob(db, clock),
            new UnpaidCashPlanSteps(db, _notifications, Substitute.For<IPlanLimitService>(), BillingModes.None(), clock,
                NullLogger<UnpaidCashPlanSteps>.Instance),
            _sweepLogger);
        await sweep.RunAsync();
    }

    private TrialExpiryWarningJob CreateWarningJob(AppDbContext db, TimeProvider clock) =>
        new(_notifications, db, _realtime, clock, BillingModes.None(), _warningLogger);

    /// <summary>The scheduled one-shot warning job (JobScheduler, at registration), run at <paramref name="at"/>.</summary>
    private async Task RunWarningJobAsync(Guid studioId, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateWarningJob(db, new TestClock(at)).ExecuteAsync(studioId);
    }

    /// <summary>The 48-hour warnings sent so far, as the trial end each one names.</summary>
    private List<string> WarningEmailsSent() =>
        _notifications.ReceivedCalls()
            .Where(c => c.GetMethodInfo().Name == nameof(INotificationService.SendEmailAsync)
                && (string)c.GetArguments()[1]! == "Your TattooOS trial expires in 48 hours")
            .Select(c => (string)c.GetArguments()[2]!)
            .ToList();

    private static string EndAsWritten(DateTime trialEnd) => $"{trialEnd:dddd, dd MMMM yyyy 'at' HH:mm} UTC";

    private async Task ShouldBeOnFreeAsync(Guid studioId)
    {
        Subscription sub = await LoadAsync(studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.PlanId.Should().Be(_freePlanId);
        sub.TrialExpiresAt.Should().BeNull();
    }

    private async Task RunTrialExpiryJobAsync(Guid studioId, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new TrialExpiryJob(db, new TestClock(at), _trialLogger).ExecuteAsync(studioId);
    }

    private async Task RunGracePeriodEndJobAsync(Guid studioId, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new GracePeriodEndJob(db, new TestClock(at), _graceLogger).ExecuteAsync(studioId);
    }

    private async Task ExtendAsync(Guid studioId, int days)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new ExtendTrialHandler(db).Handle(
            new ExtendTrialCommand(studioId, new ExtendTrialRequest(days)), CancellationToken.None);
    }

    private async Task<Subscription> LoadAsync(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.Subscriptions.AsNoTracking().SingleAsync(s => s.StudioId == studioId);
    }

    /// <summary>A plan the TattooOS team activated (ActivateSubscriptionManuallyCommand's shape): Active, Monthly,
    /// billed above zero, no POK subscription, unless a test overrides one of those.</summary>
    private async Task<Guid> SeedCashAsync(
        DateTime periodEnd, bool cancelAtPeriodEnd, bool isActive = true, decimal billed = 59m,
        string? pokId = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Plan paid = new() { Name = $"W5 {Guid.NewGuid():N}"[..20] };
        ctx.Plans.Add(paid);
        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"sw-{Guid.NewGuid():N}"[..20],
            City = "Tirane",
            IsActive = isActive,
            TrialExpiresAt = Day(-20),
        };
        ctx.Studios.Add(studio);
        ctx.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = paid.Id,
            Status = SubscriptionStatus.Active,
            BillingInterval = BillingInterval.Monthly,
            CurrentPeriodEnd = periodEnd,
            GracePeriodEnd = Day(-13),
            CancelAtPeriodEnd = cancelAtPeriodEnd,
            PokSubscriptionId = pokId,
            BilledUnitAmount = billed,
            BilledQuantity = 1,
            BilledCurrency = "eur",
        });
        await ctx.SaveChangesAsync();
        return studio.Id;
    }

    private async Task<Guid> SeedAsync(
        SubscriptionStatus status, DateTime? trialEnd, DateTime graceEnd, bool isActive = true,
        decimal? billedUnitAmount = null, bool withPaidInvoice = false)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"sw-{Guid.NewGuid():N}"[..20],
            City = "Tirane",
            IsActive = isActive,
            TrialExpiresAt = trialEnd ?? Day(14),
        };
        ctx.Studios.Add(studio);

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = status,
            TrialExpiresAt = trialEnd,
            GracePeriodEnd = graceEnd,
            CurrentPeriodEnd = trialEnd ?? graceEnd,
            BilledUnitAmount = billedUnitAmount,
            BilledQuantity = billedUnitAmount is null ? null : 1,
            BilledCurrency = billedUnitAmount is null ? null : "eur",
        };
        ctx.Subscriptions.Add(subscription);

        if (withPaidInvoice)
        {
            ctx.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
            {
                SubscriptionId = subscription.Id,
                StudioId = studio.Id,
                PokChargeId = $"charge-{Guid.NewGuid():N}",
                AmountPaid = billedUnitAmount ?? 0m,
                Currency = "eur",
                PaidAt = Day(-20),
            });
        }

        await ctx.SaveChangesAsync();
        return studio.Id;
    }
}
