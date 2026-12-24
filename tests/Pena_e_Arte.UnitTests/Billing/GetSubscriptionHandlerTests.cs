using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class GetSubscriptionHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GetSubscriptionHandlerTests() =>
        _tenant.StudioId.Returns(_studioId);

    private GetSubscriptionHandler CreateSut() => new(_db, _tenant, Substitute.For<IBillingProviderSettings>(), TimeProvider.System);

    [Fact]
    public async Task Handle_ExistingSubscription_ReturnsSubscriptionResponse()
    {
        Guid subId = await SeedSubscription(SubscriptionStatus.Trialing);

        SubscriptionResponse result = await CreateSut().Handle(new GetSubscriptionQuery(), default);

        result.Id.Should().Be(subId);
        result.StudioId.Should().Be(_studioId);
        result.Status.Should().Be(SubscriptionStatus.Trialing.ToString());
    }

    // Contract test: verifies the string values emitted over the wire match
    // the PascalCase cases the frontend switch statement expects.
    [Theory]
    [InlineData(SubscriptionStatus.Trialing, "Trialing")]
    [InlineData(SubscriptionStatus.Active, "Active")]
    [InlineData(SubscriptionStatus.PastDue, "PastDue")]
    [InlineData(SubscriptionStatus.Cancelled, "Cancelled")]
    [InlineData(SubscriptionStatus.GracePeriod, "GracePeriod")]
    public async Task Handle_Status_SerializesAsPascalCaseString(
        SubscriptionStatus status, string expected)
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Test", Slug = "test" });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = _studioId,
            Status = status,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            GracePeriodEnd = DateTime.UtcNow.AddDays(21),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(14),
        });
        await _db.SaveChangesAsync();

        SubscriptionResponse result = await CreateSut().Handle(new GetSubscriptionQuery(), default);

        result.Status.Should().Be(expected);
    }

    [Fact]
    public async Task Handle_NoSubscriptionForTenant_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(new GetSubscriptionQuery(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_SubscriptionFromDifferentTenant_ThrowsNotFoundException()
    {
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = Guid.NewGuid(),
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            GracePeriodEnd = DateTime.UtcNow.AddDays(21),
            CurrentPeriodEnd = DateTime.UtcNow.AddMonths(1)
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new GetSubscriptionQuery(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private async Task<Guid> SeedSubscription(SubscriptionStatus status)
    {
        // Studio must exist so Include(s => s.Studio) resolves correctly in InMemory
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Test Studio", Slug = "test" });

        Subscription sub = new()
        {
            StudioId = _studioId,
            Status = status,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
            GracePeriodEnd = DateTime.UtcNow.AddDays(21),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(14)
        };
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();
        return sub.Id;
    }

    // ── CASH-PLANS: the month paid by hand is over ─────────────────────────────

    private static readonly DateTimeOffset CashNow = new(2027, 1, 20, 12, 0, 0, TimeSpan.Zero);

    private async Task<SubscriptionResponse> CashPlanAsync(DateTime paidUntil, DateTime? toldAt = null, bool excluded = false)
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Test", Slug = "test", IsActive = true });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = _studioId,
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = 20m,
            CurrentPeriodEnd = paidUntil,
            CashNoticeFor = toldAt is null ? null : paidUntil,
            CashNoticeAt = toldAt,
            DunningExcludedManually = excluded,
        });
        await _db.SaveChangesAsync();
        return await new GetSubscriptionHandler(
                _db, _tenant, Substitute.For<IBillingProviderSettings>(), new FixedTimeProvider(CashNow))
            .Handle(new GetSubscriptionQuery(), default);
    }

    [Fact]
    public async Task Handle_CashPlanPastItsEnd_SaysSinceWhenAndUntilWhen()
    {
        DateTime end = CashNow.UtcDateTime.AddDays(-2);

        SubscriptionResponse told = await CashPlanAsync(end, toldAt: CashNow.UtcDateTime.AddDays(-1));

        told.CashUnpaidSince.Should().Be(end);
        told.CashMovesToFreeOn.Should().Be(CashNow.UtcDateTime.AddDays(6), "seven days after the first email");
        told.Status.Should().Be("Active", "the studio keeps everything meanwhile");
    }

    [Fact]
    public async Task Handle_CashPlanPastItsEnd_BeforeTheFirstEmail_HasSevenDaysFromNow()
    {
        SubscriptionResponse untold = await CashPlanAsync(CashNow.UtcDateTime.AddDays(-60));

        untold.CashMovesToFreeOn.Should().Be(CashNow.UtcDateTime.AddDays(7));
    }

    [Theory]
    [InlineData(1, false)]  // paid until tomorrow
    [InlineData(-1, true)]  // unpaid, but excluded: it stays, so nothing is said
    public async Task Handle_CashPlanPaidOrExcluded_SaysNothing(int endsInDays, bool excluded)
    {
        SubscriptionResponse response = await CashPlanAsync(CashNow.UtcDateTime.AddDays(endsInDays), excluded: excluded);

        response.CashUnpaidSince.Should().BeNull();
        response.CashMovesToFreeOn.Should().BeNull();
    }
}
