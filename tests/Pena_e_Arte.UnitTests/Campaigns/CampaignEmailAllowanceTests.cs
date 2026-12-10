using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Campaigns;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Campaigns;

/// <summary>CMP1: the per-plan monthly campaign-email allowance: what counts, when the month turns (UTC), and
/// what fits.</summary>
public class CampaignEmailAllowanceTests
{
    private static readonly DateTimeOffset MidDecember = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime DecemberStart = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CampaignEmailAllowanceTests() => _tenant.StudioId.Returns(_studioId);

    private CampaignEmailAllowance CreateSut(DateTimeOffset? now = null) =>
        new(_db, _tenant, new FixedTimeProvider(now ?? MidDecember));

    private async Task SeedPlan(int? maxCampaignEmails)
    {
        Plan plan = new() { Name = "Studio", AllowMarketingCampaigns = true, MaxCampaignEmailsPerMonth = maxCampaignEmails };
        _db.Plans.Add(plan);
        _db.Subscriptions.Add(new Subscription { StudioId = _studioId, PlanId = plan.Id, Plan = plan });
        await _db.SaveChangesAsync();
    }

    private async Task<Campaign> SeedCampaign(
        CampaignStatus status, int recipients, int delivered, DateTime? sentAt = null, DateTime? updatedAt = null,
        Guid? studioId = null)
    {
        Campaign campaign = new()
        {
            StudioId = studioId ?? _studioId,
            Subject = "s",
            BodyHtml = "b",
            Audience = CampaignAudience.AllClients,
            Status = status,
            RecipientCount = recipients,
            DeliveredCount = delivered,
            SentAt = sentAt,
            UpdatedAt = updatedAt ?? sentAt ?? MidDecember.UtcDateTime.AddHours(-1),
        };
        _db.Campaigns.Add(campaign);
        await _db.SaveChangesAsync();
        return campaign;
    }

    [Fact]
    public async Task GetUsage_NoSubscription_AllowsNone()
    {
        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        // CMP3: fail closed.
        usage.Limit.Should().Be(0);
        usage.Remaining.Should().Be(0);
        usage.Allows(1).Should().BeFalse();
    }

    [Fact]
    public async Task GetUsage_PlanWithNullCap_IsZero_FailClosed_AndStillCounts()
    {
        await SeedPlan(null);
        await SeedCampaign(CampaignStatus.Sent, 5000, 5000, sentAt: MidDecember.UtcDateTime.AddDays(-2));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        // CMP3 (RUN6): null used to mean unlimited; now it means none.
        usage.Limit.Should().Be(0);
        usage.Used.Should().Be(5000);
        usage.Remaining.Should().Be(0);
        usage.Allows(1).Should().BeFalse();
        usage.Allows(0).Should().BeTrue();
    }

    [Fact]
    public async Task GetUsage_MidMonth_CountsDeliveredEmailsOfCampaignsSentThisMonth()
    {
        await SeedPlan(1000);
        // Delivered, not recipients: 3 of the first campaign's 200 failed at the provider.
        await SeedCampaign(CampaignStatus.Sent, 200, 197, sentAt: DecemberStart.AddDays(2));
        await SeedCampaign(CampaignStatus.Sent, 300, 300, sentAt: MidDecember.UtcDateTime.AddHours(-3));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Limit.Should().Be(1000);
        usage.Used.Should().Be(497);
        usage.Remaining.Should().Be(503);
    }

    [Fact]
    public async Task GetUsage_MonthBoundary_IsUtc_TheFirstInstantOfTheMonthCounts_TheLastOfThePreviousDoesNot()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Sent, 400, 400, sentAt: DecemberStart.AddSeconds(-1)); // 30 Nov 23:59:59 UTC
        await SeedCampaign(CampaignStatus.Sent, 70, 70, sentAt: DecemberStart);                  // 1 Dec 00:00:00 UTC

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Used.Should().Be(70);
    }

    [Fact]
    public async Task GetUsage_AfterTheMonthTurns_StartsAgainFromZero()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Sent, 1000, 1000, sentAt: new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc));

        CampaignEmailUsage december = await CreateSut(new DateTimeOffset(2026, 12, 31, 23, 59, 59, TimeSpan.Zero))
            .GetUsageAsync(_studioId);
        CampaignEmailUsage january = await CreateSut(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero))
            .GetUsageAsync(_studioId);

        december.Remaining.Should().Be(0);
        january.Used.Should().Be(0);
        january.Remaining.Should().Be(1000);
    }

    [Fact]
    public async Task GetUsage_ACampaignThatIsSending_ReservesItsWholeAudience()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Sending, 600, 0);

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Used.Should().Be(600);
        usage.Allows(400).Should().BeTrue();
        usage.Allows(401).Should().BeFalse();
    }

    [Fact]
    public async Task GetUsage_TheCampaignBeingChecked_IsNotCountedAgainstItself()
    {
        await SeedPlan(1000);
        Campaign own = await SeedCampaign(CampaignStatus.Sending, 600, 0);
        await SeedCampaign(CampaignStatus.Sent, 100, 100, sentAt: DecemberStart.AddDays(1));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId, own.Id);

        usage.Used.Should().Be(100);
    }

    [Fact]
    public async Task GetUsage_AFailedCampaign_CountsWhatWentOutBeforeItFailed()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Failed, 500, 120, updatedAt: DecemberStart.AddDays(3));
        // Refused whole for the allowance: nothing went out, nothing counts.
        await SeedCampaign(CampaignStatus.Failed, 900, 0, updatedAt: DecemberStart.AddDays(4));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Used.Should().Be(120);
    }

    [Fact]
    public async Task GetUsage_DraftsAndOlderInFlightCampaigns_DoNotCount()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Draft, 800, 0);
        // Left in Sending since last month (its job never finished): no longer holds this month's allowance.
        await SeedCampaign(CampaignStatus.Sending, 700, 0, updatedAt: DecemberStart.AddDays(-5));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Used.Should().Be(0);
    }

    [Fact]
    public async Task GetUsage_AnotherStudiosCampaigns_AreNotCounted()
    {
        await SeedPlan(1000);
        await SeedCampaign(CampaignStatus.Sent, 900, 900, sentAt: DecemberStart.AddDays(1), studioId: Guid.NewGuid());
        await SeedCampaign(CampaignStatus.Sent, 10, 10, sentAt: DecemberStart.AddDays(1));

        CampaignEmailUsage usage = await CreateSut().GetUsageAsync(_studioId);

        usage.Used.Should().Be(10);
    }

    [Fact]
    public async Task GetUsage_ForAStudioThatIsNotTheCurrentTenant_Throws()
    {
        Func<Task> act = () => CreateSut().GetUsageAsync(Guid.NewGuid());

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    // limit, used, campaign size, fits
    [InlineData(1000, 400, 599, true)]   // under
    [InlineData(1000, 400, 600, true)]   // exactly at the limit
    [InlineData(1000, 400, 601, false)]  // one over
    [InlineData(1000, 1000, 1, false)]   // nothing left
    [InlineData(1000, 1200, 1, false)]   // already over (the plan changed): nothing left, never negative
    [InlineData(0, 0, 1, false)]         // a plan with 0
    [InlineData(0, 0, 0, true)]          // an empty audience sends nothing
    public void Allows_UnderAtAndOverTheLimit(int limit, int used, int emails, bool fits)
    {
        CampaignEmailUsage usage = new(limit, used);

        usage.Allows(emails).Should().Be(fits);
        usage.Remaining.Should().Be(Math.Max(0, limit - used));
    }

    [Fact]
    public void RefusalMessage_SaysWhatTheCampaignWouldSendAndWhatIsLeft()
    {
        CampaignEmailUsage.RefusalMessage(601, 600).Should()
            .Be("This campaign would send 601 emails; your plan has 600 left this month.");
        CampaignEmailUsage.RefusalMessage(1, 0).Should()
            .Be("This campaign would send 1 email; your plan has 0 left this month.");
    }
}
