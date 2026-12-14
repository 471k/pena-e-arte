using FluentAssertions;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Platform;

/// <summary>PB5: every tile's ok / warn / fail threshold on the admin Health page, and the cron-interval rule.</summary>
public class PlatformHealthRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    // ---------------------------------------------------------------- Core

    [Fact]
    public void Core_AllHealthy_IsOk()
    {
        HealthSectionResponse s = PlatformHealthRules.Core(
            [new("database", "Healthy", null), new("redis", "Healthy", null), new("vault", "Healthy", "Vault is unsealed")]);

        s.State.Should().Be("ok");
        s.Figures.Select(f => (f.Label, f.Text)).Should().Equal(("Database", "Healthy"), ("Redis", "Healthy"), ("Vault", "Healthy"));
    }

    [Fact]
    public void Core_NoVaultConfigured_IsOk_AndSaysSo()
    {
        HealthSectionResponse s = PlatformHealthRules.Core(
            [new("database", "Healthy", null), new("redis", "Healthy", null), new("vault", "Healthy", "No Vault configured")]);

        s.State.Should().Be("ok");
        s.Reason.Should().Contain("No Vault is configured");
    }

    [Fact]
    public void Core_VaultSealed_IsFail_NamingCardPayments()
    {
        HealthSectionResponse s = PlatformHealthRules.Core(
            [new("database", "Healthy", null), new("redis", "Healthy", null), new("vault", "Degraded", "Vault is sealed")]);

        s.State.Should().Be("fail");
        s.Reason.Should().StartWith("Vault: Degraded. Vault is sealed").And.Contain("card payment");
    }

    [Theory]
    [InlineData("database", "Unhealthy")]
    [InlineData("redis", "Degraded")]
    public void Core_DatabaseOrRedisNotHealthy_IsFail(string name, string status)
    {
        List<CoreCheckResult> checks = [new("database", "Healthy", null), new("redis", "Healthy", null), new("vault", "Healthy", null)];
        checks[checks.FindIndex(c => c.Name == name)] = new CoreCheckResult(name, status, null);

        PlatformHealthRules.Core(checks).State.Should().Be("fail");
    }

    // RUN8 Phase 12 (c3): "Degraded" could be Vault or Redis, so the tile names each check that isn't Healthy.
    [Fact]
    public void Core_OneFailingCheck_IsNamedWithItsStatus()
    {
        HealthSectionResponse s = PlatformHealthRules.Core(
            [new("database", "Healthy", null), new("redis", "Unhealthy", null), new("vault", "Healthy", "Vault is unsealed")]);

        s.State.Should().Be("fail");
        s.Reason.Should().Be("Redis: Unhealthy. Sign-ins, bookings and rate limits are affected.");
        s.Reason.Should().NotContain("Vault").And.NotContain("Database");
    }

    [Fact]
    public void Core_TwoFailingChecks_AreBothNamed_InTheTilesOrder()
    {
        HealthSectionResponse s = PlatformHealthRules.Core(
            [new("database", "Healthy", null), new("redis", "Unhealthy", null), new("vault", "Degraded", "Vault is sealed")]);

        s.Reason.Should().Be(
            "Redis: Unhealthy. Sign-ins, bookings and rate limits are affected. "
            + "Vault: Degraded. Vault is sealed: every POK card payment fails until it is fixed.");
    }

    [Fact]
    public void Core_AMissingCheck_ShowsNotChecked()
    {
        HealthSectionResponse s = PlatformHealthRules.Core([new("database", "Healthy", null), new("redis", "Healthy", null)]);

        s.Figures.Single(f => f.Label == "Vault").Text.Should().Be("Not checked");
    }

    // ---------------------------------------------------------------- Jobs

    private static BackgroundJobSnapshot Snapshot(int failed = 0, int servers = 1) =>
        new(failed, false, 0, 0, 0, servers, [], []);

    private static HealthRecurringJobResponse Rj(string state) => new("j", "Succeeded", Now, Now, state, null);

    // RUN8 Phase 12 (c2): a capped read says "500+" and "500 or more", an exact one a plain number.
    [Fact]
    public void Jobs_CappedCount_Says500Plus_NotAnExactNumber()
    {
        HealthSectionResponse s = PlatformHealthRules.Jobs(new BackgroundJobSnapshot(500, true, 0, 0, 0, 1, [], []), [Rj("ok")]);

        HealthFigureResponse failed = s.Figures.Single(f => f.Label == "Failed (24 h)");
        failed.Text.Should().Be("500+");
        failed.Count.Should().BeNull();
        s.Reason.Should().Be("500 or more background jobs failed in the last 24 hours.");
    }

    [Fact]
    public void Jobs_ExactCount_IsAPlainNumber()
    {
        HealthSectionResponse s = PlatformHealthRules.Jobs(new BackgroundJobSnapshot(500, false, 0, 0, 0, 1, [], []), [Rj("ok")]);

        HealthFigureResponse failed = s.Figures.Single(f => f.Label == "Failed (24 h)");
        failed.Count.Should().Be(500);
        failed.Text.Should().BeNull();
        s.Reason.Should().Be("500 jobs failed in the last 24 hours.");
    }

    [Theory]
    [InlineData(500, -1, true)]    // full read, the oldest still inside the 24 h: more may exist
    [InlineData(500, 0, true)]     // the oldest exactly at the window's start: still inside
    [InlineData(500, 1, false)]    // full read, the oldest older than the window: every one inside was read
    [InlineData(499, -1, false)]   // not a full read: everything was read
    public void HangfireMonitor_CountIsCapped_OnlyForAFullReadWhoseOldestIsInsideTheWindow(
        int read, int oldestHoursBeforeWindow, bool capped)
    {
        DateTime since = Now.AddHours(-24);
        HangfireJobMonitor.CountIsCapped(read, since.AddHours(-oldestHoursBeforeWindow), since).Should().Be(capped);
    }

    [Fact]
    public void Jobs_NoFailures_AllOnTime_IsOk() =>
        PlatformHealthRules.Jobs(Snapshot(), [Rj("ok"), Rj("ok")]).State.Should().Be("ok");

    [Fact]
    public void Jobs_AFailure_IsWarn() =>
        PlatformHealthRules.Jobs(Snapshot(failed: 1), [Rj("ok")]).State.Should().Be("warn");

    [Fact]
    public void Jobs_OneLateRecurringJob_IsWarn() =>
        PlatformHealthRules.Jobs(Snapshot(), [Rj("warn"), Rj("ok")]).State.Should().Be("warn");

    [Fact]
    public void Jobs_ThreeLateRecurringJobs_IsFail() =>
        PlatformHealthRules.Jobs(Snapshot(), [Rj("warn"), Rj("warn"), Rj("warn")]).State.Should().Be("fail");

    [Fact]
    public void Jobs_NoServer_IsFail() =>
        PlatformHealthRules.Jobs(Snapshot(servers: 0), []).State.Should().Be("fail");

    // ---------------------------------------------------------------- Recurring jobs and cron intervals

    [Theory]
    [InlineData("*/5 * * * *", 5)]
    [InlineData("4,19,34,49 * * * *", 15)]
    [InlineData("17 * * * *", 60)]
    [InlineData("0 4 * * *", 1440)]
    [InlineData("40 12 * * 1-5", 3 * 1440)] // Friday to Monday
    [InlineData("0 8 1 * *", 31 * 1440)]
    public void CronInterval_IsTheLongestGap(string cron, int minutes) =>
        PlatformHealthRules.CronInterval(cron).Should().Be(TimeSpan.FromMinutes(minutes));

    [Theory]
    [InlineData("")]
    [InlineData("0 0 * * * *")]
    [InlineData("0 0 1 1 *")]
    [InlineData("nonsense")]
    public void CronInterval_UnknownShapes_AreNull(string cron) =>
        PlatformHealthRules.CronInterval(cron).Should().BeNull();

    private static RecurringJobInfo Job(string cron, DateTime? last, string? state = "Succeeded", DateTime? created = null) =>
        new("job", cron, last, state, Now.AddMinutes(5), created ?? Now.AddDays(-30));

    [Fact]
    public void RecurringJob_RanWithinTwiceItsInterval_IsOk() =>
        PlatformHealthRules.RecurringJob(Job("17 * * * *", Now.AddMinutes(-119)), Now).State.Should().Be("ok");

    [Fact]
    public void RecurringJob_OlderThanTwiceItsInterval_IsLate()
    {
        HealthRecurringJobResponse r = PlatformHealthRules.RecurringJob(Job("17 * * * *", Now.AddMinutes(-121)), Now);

        r.State.Should().Be("warn");
        r.Reason.Should().StartWith("Late");
    }

    [Fact]
    public void RecurringJob_LastRunFailed_IsWarn()
    {
        HealthRecurringJobResponse r = PlatformHealthRules.RecurringJob(Job("*/5 * * * *", Now.AddMinutes(-1), "Failed"), Now);

        r.State.Should().Be("warn");
        r.Reason.Should().Be("Its last run failed.");
    }

    [Fact]
    public void RecurringJob_WeekdayJobOnMondayMorning_IsNotLate() =>
        // Last ran Friday 17:00; Monday 09:00 is 64 h later, under twice the 3-day weekend gap.
        PlatformHealthRules.RecurringJob(Job("0 17 * * 1-5", Now.AddHours(-64)), Now).State.Should().Be("ok");

    [Fact]
    public void RecurringJob_NeverRan_IsWarnOnlyOnceItShouldHave()
    {
        PlatformHealthRules.RecurringJob(Job("0 4 * * *", null, null, created: Now.AddHours(-1)), Now).State.Should().Be("ok");
        PlatformHealthRules.RecurringJob(Job("0 4 * * *", null, null, created: Now.AddDays(-3)), Now).Reason.Should().Be("Has never run.");
    }

    // ---------------------------------------------------------------- Studio subscriptions

    private static SubscriptionHealthInput Subs(
        int failed = 0, int refunds = 0, DateTime? oldestDue = null, Dictionary<string, int>? charges = null,
        RecurringJobInfo? reconciliation = null) =>
        new(10, failed, charges ?? [], refunds, oldestDue, reconciliation ?? Job("41 * * * *", Now.AddMinutes(-20)));

    [Fact]
    public void Subscriptions_Quiet_IsOk() => PlatformHealthRules.Subscriptions(Subs(), Now).State.Should().Be("ok");

    [Fact]
    public void Subscriptions_RefundsToPay_NotOverdue_IsOk() =>
        PlatformHealthRules.Subscriptions(Subs(refunds: 2, oldestDue: Now.AddDays(3)), Now).State.Should().Be("ok");

    [Fact]
    public void Subscriptions_ARefundPastItsDueDate_IsFail() =>
        PlatformHealthRules.Subscriptions(Subs(refunds: 1, oldestDue: Now.AddMinutes(-1)), Now).State.Should().Be("fail");

    [Theory]
    [InlineData(1, "warn")]
    [InlineData(2, "warn")]
    [InlineData(3, "fail")]
    public void Subscriptions_FailedEvents(int failed, string state) =>
        PlatformHealthRules.Subscriptions(Subs(failed: failed), Now).State.Should().Be(state);

    [Fact]
    public void Subscriptions_AFailedPeriodEndCharge_IsWarn() =>
        PlatformHealthRules.Subscriptions(Subs(charges: new() { ["Failed"] = 1, ["Completed"] = 4 }), Now).State.Should().Be("warn");

    [Fact]
    public void Subscriptions_ReconciliationLate_IsWarn() =>
        PlatformHealthRules.Subscriptions(Subs(reconciliation: Job("41 * * * *", Now.AddHours(-3))), Now).State.Should().Be("warn");

    // ---------------------------------------------------------------- Deposits, webhooks, messages

    [Theory]
    [InlineData(5, 2, "ok")]   // fewer than 3 failures
    [InlineData(5, 3, "ok")]   // more succeeded than failed
    [InlineData(1, 3, "warn")]
    public void Deposits(int taken, int failed, string state) =>
        PlatformHealthRules.Deposits(new DepositHealthInput(3, taken, 0, failed)).State.Should().Be(state);

    [Theory]
    [InlineData(0, 0, "ok")]
    [InlineData(100, 0, "ok")]
    [InlineData(100, 1, "warn")]
    [InlineData(100, 10, "warn")] // 10 failures but a small share
    [InlineData(20, 10, "fail")]
    public void Webhooks(int attempts, int failed, string state) =>
        PlatformHealthRules.Webhooks(new WebhookHealthInput(attempts, failed)).State.Should().Be(state);

    [Theory]
    [InlineData(10, 0, 0, 0, "ok")]
    [InlineData(10, 1, 0, 0, "warn")]
    [InlineData(1, 5, 0, 0, "warn")] // some still go out
    [InlineData(0, 5, 0, 0, "fail")] // nothing goes out
    [InlineData(10, 0, 0, 5, "fail")] // SMS provider down
    public void Messages(int emailSent, int emailFailed, int smsSent, int smsFailed, string state) =>
        PlatformHealthRules.Messages(new MessageHealthInput(emailSent, emailFailed, smsSent, smsFailed)).State.Should().Be(state);

    // ---------------------------------------------------------------- Hangfire mapping

    [Theory]
    [InlineData("MySqlConnector.MySqlException", "MySqlException")]
    [InlineData("TimeoutException", "TimeoutException")]
    [InlineData(null, "Unknown")]
    public void HangfireJobMonitor_KeepsOnlyTheExceptionTypesShortName(string? full, string expected) =>
        HangfireJobMonitor.ExceptionType(full).Should().Be(expected);
}
