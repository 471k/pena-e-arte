using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

[Collection("Database")]
public class TrialExpiryWarningJobTests(DatabaseFixture fixture)
{
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();

    private readonly ListLogger<TrialExpiryWarningJob> _logger = new();

    // The POK merchant this class's yearly POK plans are provisioned on; its own, so other classes' rows never count.
    private readonly string _merchant = $"merchant-tw-{Guid.NewGuid():N}";

    private TrialExpiryWarningJob CreateSut(
        AppDbContext db, TimeProvider? clock = null, IBillingProviderSettings? billing = null) =>
        new(_notifications, db, _realtime, clock ?? TimeProvider.System, billing ?? BillingModes.Pok(_merchant), _logger);

    // ── The email says what happens at the end: Free (W1 S3; W9: the only outcome, in Pok and None mode) ──────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_SaysTheStudioMovesToFree_NeverReadOnlyGrace(bool pokMode)
    {
        DateTime trialEnd = DateTime.UtcNow.AddHours(47);
        Guid studioId = await SeedStudio("owner@pokmode.com", trialEnd: trialEnd, studioTrialEnd: trialEnd);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db, billing: pokMode ? BillingModes.Pok(_merchant) : BillingModes.None()).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            "owner@pokmode.com", "Your TattooOS trial expires in 48 hours",
            Arg.Is<string>(body =>
                body.Contains("your studio moves to the Free plan. Nothing is billed and your data stays.")
                && !body.Contains("grace period") && !body.Contains("read-only") && !body.Contains("suspended")),
            Arg.Any<CancellationToken>());
    }

    // ── Stored date and status win over the schedule (28 Nov) ────────────────────

    [Fact]
    public async Task ExecuteAsync_SubscriptionNotTrialing_SendsNothing()
    {
        Guid studioId = await SeedStudio("owner@grace.com", status: SubscriptionStatus.GracePeriod);

        await RunAndExpectSkip(studioId, "status is GracePeriod");
    }

    [Fact]
    public async Task ExecuteAsync_TrialEndMovedOutsideTheWindow_SendsNothing()
    {
        // An admin extended the trial by 30 days after this job was scheduled for the old end.
        Guid studioId = await SeedStudio("owner@extended.com", trialEnd: DateTime.UtcNow.AddDays(32));

        await RunAndExpectSkip(studioId, "trial end moved to ");
    }

    [Fact]
    public async Task ExecuteAsync_TrialEndAlreadyPassed_SendsNothing()
    {
        Guid studioId = await SeedStudio("owner@late.com", trialEnd: DateTime.UtcNow.AddMinutes(-5));

        await RunAndExpectSkip(studioId, "has passed");
    }

    [Fact]
    public async Task ExecuteAsync_SubscriptionMissing_SendsNothing()
    {
        Guid studioId = await SeedStudio("owner@nosub.com", withSubscription: false);

        await RunAndExpectSkip(studioId, "no subscription");
    }

    [Theory]
    [InlineData(59, true)]   // 48 h 59 min ahead: inside WarningLead + WindowTolerance
    [InlineData(61, false)]  // 49 h 1 min ahead: outside
    public async Task ExecuteAsync_WindowEdge_IsFortyEightHoursPlusOneHourTolerance(int minutesPastFortyEight, bool sends)
    {
        DateTime trialEnd = DateTime.UtcNow.AddDays(10);
        Guid studioId = await SeedStudio($"owner@edge{minutesPastFortyEight}.com", trialEnd: trialEnd);
        TestClock clock = new(trialEnd.AddHours(-48).AddMinutes(-minutesPastFortyEight));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db, clock).ExecuteAsync(studioId);

        await _notifications.Received(sends ? 1 : 0).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_EmailShowsTheSubscriptionTrialEnd()
    {
        DateTime trialEnd = new DateTime(DateTime.UtcNow.Year + 1, 3, 9, 14, 30, 0, DateTimeKind.Utc);
        Guid studioId = await SeedStudio("owner@date.com", trialEnd: trialEnd, studioTrialEnd: trialEnd.AddDays(-5));
        TestClock clock = new(trialEnd.AddHours(-47));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db, clock).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains($"{trialEnd:dddd, dd MMMM yyyy} at 14:30 UTC")),
            Arg.Any<CancellationToken>());
    }

    // 10 Dec 2026: the warning is claimed for the trial end it names, so a second run (a Hangfire re-run, or the
    // hourly sweep) sends nothing more for the same end.
    [Fact]
    public async Task ExecuteAsync_SecondRunForTheSameTrialEnd_SendsNothingMore()
    {
        Guid studioId = await SeedStudio("owner@twice.com");

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await CreateSut(db).ExecuteAsync(studioId);
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        _logger.Messages(LogLevel.Information).Last().Should()
            .StartWith($"TrialExpiryWarningJob {studioId}: skipped, already warned for trial end ");
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await verify.Subscriptions.AsNoTracking().SingleAsync(s => s.StudioId == studioId);
        sub.TrialWarningSentFor.Should().Be(sub.TrialExpiresAt);
    }

    private async Task RunAndExpectSkip(Guid studioId, string reason)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.DidNotReceive().SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _realtime.DidNotReceive().NotifyStudioAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        (await verify.NotificationLogs.CountAsync()).Should().Be(0);
        _logger.Messages(LogLevel.Information).Should().ContainSingle()
            .Which.Should().StartWith($"TrialExpiryWarningJob {studioId}: skipped, ").And.Contain(reason);
    }

    [Fact]
    public async Task ExecuteAsync_ValidStudio_SendsEmailToOwner()
    {
        Guid studioId = await SeedStudio("owner@mystudio.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            "owner@mystudio.com",
            Arg.Is<string>(s => s.Contains("48 hours")),
            Arg.Any<string>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_ValidStudio_WritesSuccessNotificationLog()
    {
        Guid studioId = await SeedStudio("owner@success.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog? log = await verify.NotificationLogs
            .FirstOrDefaultAsync(n => n.Channel == NotificationChannel.Email);
        log.Should().NotBeNull();
        log!.IsSuccess.Should().BeTrue();
        log.StudioId.Should().Be(studioId);
        log.RecipientType.Should().Be(NotificationRecipientType.Studio);
    }

    [Fact]
    public async Task ExecuteAsync_EmailFails_WritesFailedNotificationLog()
    {
        Guid studioId = await SeedStudio("owner@fail.com");

        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                      .ThrowsAsync(new InvalidOperationException("SMTP down"));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(studioId);
        NotificationLog? log = await verify.NotificationLogs
            .FirstOrDefaultAsync(n => n.Channel == NotificationChannel.Email);
        log.Should().NotBeNull();
        log!.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_EmailFails_DoesNotThrow()
    {
        Guid studioId = await SeedStudio("owner@nothrow.com");

        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
                      .ThrowsAsync(new InvalidOperationException("SMTP down"));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).ExecuteAsync(studioId);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_UnknownStudioId_DoesNotSendOrThrow()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).ExecuteAsync(Guid.NewGuid());

        await act.Should().NotThrowAsync();
        await _notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_ValidStudio_PushesNotificationReceivedEvent()
    {
        Guid studioId = await SeedStudio("owner@realtime.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_ValidStudio_PushesRecipientNameResolvedFromStudio()
    {
        Guid studioId = await SeedStudio("owner@names.com", name: "Tinta Viva");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _realtime.Received(1).NotifyStudioAsync(
            studioId, "NotificationReceived",
            Arg.Is<NotificationLogResponse>(r => r.RecipientName == "Tinta Viva"),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_EmailBodyContainsStudioName()
    {
        Guid studioId = await SeedStudio("owner@body.com", name: "Tinta Viva");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains("Tinta Viva")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_EmailBody_NamesNoTrialLength()
    {
        // REF1: a studio that registered with a referral code has a 44-day trial, and an admin can extend any
        // trial, so the email must not call it a "14-day" trial.
        Guid studioId = await SeedStudio("owner@length.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains("Your free trial of") && !body.Contains("14-day") && !body.Contains("44-day")),
            Arg.Any<CancellationToken>());
    }

    // ── Yearly saving paragraph (D7, §7.4) ───────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_EveryPaidTierHasSameWholeMonthsFreeYearly_ShowsCatalogWideLine()
    {
        await ResetPlansAsync();
        await SeedPurchasableTier("Starter", 29m, 290m);
        await SeedPurchasableTier("Growth", 59m, 590m);
        await SeedPurchasableTier("Premium", 79m, 790m);
        Guid studioId = await SeedStudio("owner@all-yearly.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains("Pay yearly and get 2 months free.")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_OnlySomePaidTiersHavePurchasableYearly_NamesThem()
    {
        await ResetPlansAsync();
        // Starter has a Yearly row with no yearly POK plan on sale (not purchasable, D4);
        // Premium's yearly POK plan is on sale.
        await SeedPlan("Starter", 29m, yearlyPrice: 290m, yearlySoldOnPok: false);
        await SeedPurchasableTier("Premium", 79m, 790m);
        Guid studioId = await SeedStudio("owner@some-yearly.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(body => body.Contains("Yearly billing is available on Premium — 2 months free.")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_NoPurchasableYearlyPrice_OmitsParagraph()
    {
        await ResetPlansAsync();
        await SeedPlan("Starter", 29m, yearlyPrice: null, yearlySoldOnPok: false);
        Guid studioId = await SeedStudio("owner@no-yearly.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(body => !body.Contains("months free") && !body.Contains("Yearly billing is available")),
            Arg.Any<CancellationToken>());
    }

    // W9: with Billing:Provider = None nothing can be bought, so the email never advertises yearly billing, even when
    // the yearly POK plans exist in the table.
    [Fact]
    public async Task ExecuteAsync_NoneMode_OmitsTheYearlyParagraph()
    {
        await ResetPlansAsync();
        await SeedPurchasableTier("Premium", 79m, 790m);
        Guid studioId = await SeedStudio("owner@none-mode.com");

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db, billing: BillingModes.None()).ExecuteAsync(studioId);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(),
            Arg.Is<string>(body => !body.Contains("months free") && !body.Contains("Yearly billing is available")),
            Arg.Any<CancellationToken>());
    }

    // Deactivate rather than delete — the "Database" collection shares one physical DB
    // across every integration test class, so other tests' Plan rows may already be
    // referenced by their own Subscriptions (delete would violate that FK). Flipping
    // IsActive false makes them invisible to BuildYearlySavingParagraphAsync's active-
    // price filters without touching anything another test still depends on.
    private async Task ResetPlansAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        List<PlanPrice> active = await db.PlanPrices.Where(pp => pp.IsActive).ToListAsync();
        foreach (PlanPrice pp in active)
            pp.IsActive = false;
        await db.SaveChangesAsync();
    }

    private Task SeedPurchasableTier(string name, decimal monthlyPrice, decimal yearlyPrice) =>
        SeedPlan(name, monthlyPrice, yearlyPrice, yearlySoldOnPok: true);

    /// <summary>A tier with its Monthly (and optionally Yearly) price. <paramref name="yearlySoldOnPok"/>: a yearly POK
    /// plan is on sale for it on this class's merchant, which is what makes its yearly price purchasable (W9).</summary>
    private async Task SeedPlan(
        string name, decimal monthlyPrice, decimal? yearlyPrice, bool yearlySoldOnPok)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Plan plan = new() { Name = name };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = monthlyPrice });
        if (yearlyPrice is decimal yp)
            plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = yp });
        db.Plans.Add(plan);
        if (yearlySoldOnPok && yearlyPrice is decimal sold)
        {
            db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
            {
                PlanId = plan.Id,
                BillingInterval = BillingInterval.Yearly,
                Currency = "ALL",
                Amount = sold,
                PokMerchantId = _merchant,
                PokPlanId = $"pokplan-{Guid.NewGuid():N}",
                WebhookSecretPath = "platform/pok-merchants/test",
                CreatedAt = DateTime.UtcNow,
            });
        }
        await db.SaveChangesAsync();
    }

    private async Task<Guid> SeedStudio(
        string ownerEmail, string name = "Test Studio",
        SubscriptionStatus status = SubscriptionStatus.Trialing, DateTime? trialEnd = null,
        bool withSubscription = true, DateTime? studioTrialEnd = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        DateTime end = trialEnd ?? DateTime.UtcNow.AddDays(2);
        Studio studio = new()
        {
            Name = name,
            Slug = ("s-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Porto",
            OwnerEmail = ownerEmail,
            IsActive = true,
            TrialExpiresAt = studioTrialEnd ?? end
        };
        ctx.Studios.Add(studio);

        if (withSubscription)
        {
            ctx.Subscriptions.Add(new Subscription
            {
                StudioId = studio.Id,
                Status = status,
                TrialExpiresAt = end,
                GracePeriodEnd = end.AddDays(7),
                CurrentPeriodEnd = end
            });
        }

        await ctx.SaveChangesAsync();
        return studio.Id;
    }
}
