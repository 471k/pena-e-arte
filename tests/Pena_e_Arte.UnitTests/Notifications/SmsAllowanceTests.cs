using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Notifications;

/// <summary>W3 (D7, R1-R5): the per-plan SMS allowance and what happens when it is used up.</summary>
public class SmsAllowanceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime MonthStart = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IDistributedCache _cache = new MemoryDistributedCache(Options.Create(new MemoryDistributedCacheOptions()));
    private readonly Guid _studioId = Guid.NewGuid();

    private SmsAllowance CreateSut(IAppDbContext? db = null, DateTimeOffset? now = null) =>
        new(db ?? _db, _notifications, _cache, new FixedTimeProvider(now ?? Now), NullLogger<SmsAllowance>.Instance);

    private async Task SeedPlan(int? maxSms, Guid? studioId = null)
    {
        Plan plan = new() { Id = Guid.NewGuid(), Name = $"Plan {maxSms}", YearlyDiscountPercent = 0, MaxSmsPerMonth = maxSms };
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId ?? _studioId,
            PlanId = plan.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(30),
            GracePeriodEnd = Now.UtcDateTime.AddDays(37),
        });
        await _db.SaveChangesAsync();
    }

    private async Task SeedSms(int count, Guid? studioId = null, bool success = true,
        NotificationChannel channel = NotificationChannel.Sms, DateTime? createdAt = null, DateTime? sentAt = null)
    {
        for (int i = 0; i < count; i++)
            _db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studioId ?? _studioId,
                RecipientType = NotificationRecipientType.Client,
                Channel = channel,
                Body = "x",
                IsSuccess = success,
                CreatedAt = createdAt ?? Now.UtcDateTime.AddHours(-1),
                SentAt = sentAt,
            });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task NoSubscription_IsUnlimited()
    {
        (await CreateSut().CanSendAsync(_studioId)).Should().BeTrue();
    }

    /// <param name="trialStart">The subscription row's CreatedAt, written at registration: the trial's start (RUN8 Phase
    /// 9). Pinned, never the wall clock: the default is this test month's start.</param>
    private async Task SeedTrial(Guid? studioId = null, DateTime? trialStart = null)
    {
        _db.Subscriptions.Add(new Subscription
        {
            CreatedAt = trialStart ?? MonthStart,
            StudioId = studioId ?? _studioId,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = Now.UtcDateTime.AddDays(14),
            CurrentPeriodEnd = Now.UtcDateTime.AddDays(14),
            GracePeriodEnd = Now.UtcDateTime.AddDays(21),
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public void TrialAllowance_Is120_LikeStudio_F5()
    {
        TrialPolicy.SmsDuringTrial.Should().Be(120);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(119, true)]
    [InlineData(120, false)]
    [InlineData(121, false)]
    public async Task TrialWithNoPlanYet_SendsUntilTheTrialAllowanceIsUsed_F5(int sent, bool canSend)
    {
        await SeedTrial();
        await SeedSms(sent);

        (await CreateSut().CanSendAsync(_studioId)).Should().Be(canSend);
    }

    [Fact]
    public async Task TrialAllowance_CountsOnlySuccessfulSmsThisUtcMonth_F5()
    {
        await SeedTrial();
        await SeedSms(119);
        await SeedSms(10, success: false);
        await SeedSms(10, channel: NotificationChannel.Email);
        await SeedSms(10, createdAt: MonthStart.AddSeconds(-1));

        (await CreateSut().CanSendAsync(_studioId)).Should().BeTrue();
    }

    [Fact]
    public async Task TheMonth_IsReadFromSentAt_NotTheWallClockCreatedAt_ClockSweep()
    {
        await SeedTrial();
        // Sent last month by the injected clock, CreatedAt (DateTime.UtcNow) this month: not counted.
        await SeedSms(TrialPolicy.SmsDuringTrial, sentAt: MonthStart.AddSeconds(-1), createdAt: MonthStart.AddDays(2));

        (await CreateSut().CanSendAsync(_studioId)).Should().BeTrue();
    }

    [Fact]
    public async Task ASmsSentThisMonth_CountsEvenWhenTheWallClockCreatedAtIsAnotherMonth_ClockSweep()
    {
        await SeedTrial();
        await SeedSms(TrialPolicy.SmsDuringTrial, sentAt: MonthStart.AddDays(1), createdAt: MonthStart.AddMonths(-2));

        (await CreateSut().CanSendAsync(_studioId)).Should().BeFalse();
    }

    // ---- RUN8 Phase 9: 120 per trial, not per calendar month ----

    [Fact]
    public async Task A_trial_starting_25_January_with_100_sent_by_31_January_gets_20_more_in_February_then_none()
    {
        DateTime trialStart = new(2027, 1, 25, 10, 0, 0, DateTimeKind.Utc);
        DateTimeOffset february = new(2027, 2, 3, 12, 0, 0, TimeSpan.Zero);
        await SeedTrial(trialStart: trialStart);
        await SeedSms(100, sentAt: new DateTime(2027, 1, 30, 9, 0, 0, DateTimeKind.Utc));
        await SeedSms(5, sentAt: trialStart.AddMinutes(-1)); // before the trial: never counted

        SmsAllowance sut = CreateSut(now: february);
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(100, "January's texts still count in February");
        (await sut.CanSendAsync(_studioId)).Should().BeTrue();

        await SeedSms(19, sentAt: new DateTime(2027, 2, 2, 9, 0, 0, DateTimeKind.Utc));
        await sut.InvalidateSmsUsageAsync(_studioId);
        (await sut.CanSendAsync(_studioId)).Should().BeTrue("119 of 120");

        await SeedSms(1, sentAt: new DateTime(2027, 2, 3, 9, 0, 0, DateTimeKind.Utc));
        await sut.InvalidateSmsUsageAsync(_studioId);
        (await sut.CanSendAsync(_studioId)).Should().BeFalse("120 for the whole trial, not 120 again in February");
    }

    [Fact]
    public async Task A_44_day_referral_trial_is_capped_at_120_in_total()
    {
        DateTime trialStart = new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        await SeedTrial(trialStart: trialStart);
        await SeedSms(60, sentAt: new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc));
        await SeedSms(60, sentAt: new DateTime(2027, 1, 10, 9, 0, 0, DateTimeKind.Utc));

        (await CreateSut(now: new DateTimeOffset(2027, 1, 12, 12, 0, 0, TimeSpan.Zero)).CanSendAsync(_studioId))
            .Should().BeFalse("60 in December and 60 in January are the trial's 120");
    }

    [Fact]
    public async Task A_plans_monthly_count_is_unchanged_and_never_reads_the_trials_cached_count()
    {
        DateTimeOffset february = new(2027, 2, 3, 12, 0, 0, TimeSpan.Zero);
        await SeedTrial(trialStart: new DateTime(2027, 1, 20, 0, 0, 0, DateTimeKind.Utc));
        await SeedSms(100, sentAt: new DateTime(2027, 1, 30, 9, 0, 0, DateTimeKind.Utc));
        await SeedSms(3, sentAt: new DateTime(2027, 2, 1, 9, 0, 0, DateTimeKind.Utc));
        SmsAllowance sut = CreateSut(now: february);
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(103, "the trial's count, now cached");

        // The studio chooses Solo (50 a month): the same subscription row gets a plan.
        Plan solo = new() { Id = Guid.NewGuid(), Name = "Solo", YearlyDiscountPercent = 0, MaxSmsPerMonth = 50 };
        _db.Plans.Add(solo);
        Subscription row = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        row.PlanId = solo.Id;
        row.Status = SubscriptionStatus.Active;
        await _db.SaveChangesAsync();

        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(3, "a plan counts from the month start, under its own key");
        (await sut.CanSendAsync(_studioId)).Should().BeTrue();
    }

    [Fact]
    public async Task TrialAllowance_IsPerStudio_TenantIsolation_F5()
    {
        Guid otherStudio = Guid.NewGuid();
        await SeedTrial();
        await SeedTrial(otherStudio);
        await SeedSms(TrialPolicy.SmsDuringTrial, otherStudio);

        SmsAllowance sut = CreateSut();
        (await sut.CanSendAsync(_studioId)).Should().BeTrue();
        (await sut.CanSendAsync(otherStudio)).Should().BeFalse();
    }

    [Fact]
    public async Task PlanWithNoSmsLimit_IsUnlimited()
    {
        await SeedPlan(null);
        await SeedSms(1000);

        (await CreateSut().CanSendAsync(_studioId)).Should().BeTrue();
    }

    [Fact]
    public async Task Free_ZeroAllowance_NeverSends()
    {
        await SeedPlan(0);

        (await CreateSut().CanSendAsync(_studioId)).Should().BeFalse();
    }

    [Theory]
    [InlineData(49, true)]
    [InlineData(50, false)]
    [InlineData(51, false)]
    public async Task Solo_SendsUntilFiftyAreUsed(int sent, bool canSend)
    {
        await SeedPlan(50);
        await SeedSms(sent);

        (await CreateSut().CanSendAsync(_studioId)).Should().Be(canSend);
    }

    [Fact]
    public async Task OnlySuccessfulSmsSinceTheUtcMonthStart_Count_R2()
    {
        await SeedPlan(2);
        await SeedSms(1);                                              // counts
        await SeedSms(5, success: false);                              // failed: costs nothing
        await SeedSms(5, channel: NotificationChannel.Email);          // not SMS
        await SeedSms(5, createdAt: MonthStart.AddSeconds(-1));        // last month
        await SeedSms(1, createdAt: MonthStart);                       // first instant of this month: counts

        SmsAllowance sut = CreateSut();
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(2);
        (await sut.CanSendAsync(_studioId)).Should().BeFalse();
    }

    [Fact]
    public async Task AnotherStudiosSms_NeverCount_TenantIsolation()
    {
        Guid otherStudio = Guid.NewGuid();
        await SeedPlan(50);
        await SeedPlan(50, otherStudio);
        await SeedSms(50, otherStudio);

        SmsAllowance sut = CreateSut();
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(0);
        (await sut.CanSendAsync(_studioId)).Should().BeTrue();
        (await sut.CanSendAsync(otherStudio)).Should().BeFalse();
    }

    [Fact]
    public async Task TheCount_IsCached_UntilInvalidated()
    {
        await SeedPlan(50);
        await SeedSms(49);
        SmsAllowance sut = CreateSut();
        (await sut.CanSendAsync(_studioId)).Should().BeTrue();

        await SeedSms(1);
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(49, "the 30 s cache still holds the earlier count");

        await sut.InvalidateSmsUsageAsync(_studioId);
        (await sut.CountSentInPeriodAsync(_studioId)).Should().Be(50);
        (await sut.CanSendAsync(_studioId)).Should().BeFalse();
    }

    [Fact]
    public async Task ACheckThatFails_LetsTheSmsGo_AndNeverThrows_R3()
    {
        IAppDbContext broken = Substitute.For<IAppDbContext>();
        broken.Subscriptions.Throws(new InvalidOperationException("database down"));

        (await CreateSut(broken).CanSendAsync(_studioId)).Should().BeTrue();
    }

    private SmsFallback Fallback(bool alreadyEmailed, string? email = "client@example.com") => new(
        _studioId, "Test", alreadyEmailed, email, "Appointment Confirmed", "<p>body</p>",
        Guid.NewGuid(), NotificationRecipientType.Client, Guid.NewGuid());

    [Theory]
    [InlineData("ManualReminder", "Reminder")]
    [InlineData("AppointmentReminder", "Reminder")]
    [InlineData("Test", null)]
    public async Task FallBack_EmailInstead_KeepsAReminderAReminder_W6(string path, string? kind)
    {
        SmsFallback fallback = Fallback(alreadyEmailed: false) with { Path = path };

        await CreateSut().FallBackAsync(fallback);

        _db.NotificationLogs.Single().Kind.Should().Be(kind);
    }

    [Fact]
    public async Task FallBack_WhenTheEventAlreadyEmailed_SendsNothingMore()
    {
        SmsFallbackResult result = await CreateSut().FallBackAsync(Fallback(alreadyEmailed: true));

        result.Outcome.Should().Be(SmsFallbackOutcome.SkippedAlreadyEmailed);
        result.Log.Should().BeNull();
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        _db.NotificationLogs.Should().BeEmpty();
    }

    [Fact]
    public async Task FallBack_OnAnSmsOnlyEvent_SendsTheEmailInstead_WithTheSuffixedSubject()
    {
        SmsFallback fallback = Fallback(alreadyEmailed: false);

        SmsFallbackResult result = await CreateSut().FallBackAsync(fallback);

        result.Outcome.Should().Be(SmsFallbackOutcome.SentByEmail);
        await _notifications.Received(1).SendEmailAsync(
            "client@example.com", "Appointment Confirmed (SMS allowance used)", "<p>body</p>", Arg.Any<CancellationToken>());
        NotificationLog log = _db.NotificationLogs.Single();
        log.Channel.Should().Be(NotificationChannel.Email);
        log.Subject.Should().Be("Appointment Confirmed (SMS allowance used)");
        log.IsSuccess.Should().BeTrue();
        log.StudioId.Should().Be(_studioId);
        log.AppointmentId.Should().Be(fallback.AppointmentId);
        result.Log.Should().BeSameAs(log);
    }

    [Fact]
    public async Task FallBack_WithNoEmailAddress_SendsNothing_AndDoesNotThrow()
    {
        SmsFallbackResult result = await CreateSut().FallBackAsync(Fallback(alreadyEmailed: false, email: null));

        result.Outcome.Should().Be(SmsFallbackOutcome.NothingSent);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        _db.NotificationLogs.Should().BeEmpty();
    }

    [Fact]
    public async Task FallBack_EmailFailure_IsLoggedAsFailed_AndDoesNotThrow()
    {
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("provider down"));

        SmsFallbackResult result = await CreateSut().FallBackAsync(Fallback(alreadyEmailed: false));

        result.Outcome.Should().Be(SmsFallbackOutcome.EmailFailed);
        _db.NotificationLogs.Single().IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task CheckOrFallBack_UnderTheAllowance_ReturnsTrue_AndDoesNotFallBack()
    {
        await SeedPlan(50);

        (await CreateSut().CheckOrFallBackAsync(Fallback(alreadyEmailed: false))).Should().BeTrue();

        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task CheckOrFallBack_AtTheAllowance_ReturnsFalse_AndFallsBack()
    {
        await SeedPlan(0);

        (await CreateSut().CheckOrFallBackAsync(Fallback(alreadyEmailed: false))).Should().BeFalse();

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), "Appointment Confirmed (SMS allowance used)", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
