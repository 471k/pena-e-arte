using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class CancelPlanChangeHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CancelPlanChangeHandlerTests() =>
        _tenant.StudioId.Returns(_studioId);

    private CancelPlanChangeHandler CreateSut() =>
        new(_db, _tenant, NullLogger<CancelPlanChangeHandler>.Instance);

    // W9: only the stored pending plan is cleared; there is no provider schedule to release.
    [Theory]
    [InlineData(null)]
    [InlineData("sub_123")]
    public async Task Handle_PendingChange_ClearsPendingPlan(string? stripeSubId)
    {
        await SeedSubscription(pendingPlanId: Guid.NewGuid(), stripeSubId: stripeSubId);

        SubscriptionResponse result = await CreateSut().Handle(new CancelPlanChangeCommand(), default);

        result.PendingPlanId.Should().BeNull();
        _db.Subscriptions.Single(s => s.StudioId == _studioId).PendingPlanId.Should().BeNull();
    }

    [Fact]
    public async Task Handle_PendingChange_ClearsPendingBillingInterval()
    {
        await SeedSubscription(pendingPlanId: Guid.NewGuid(), stripeSubId: "sub_123", pendingBillingInterval: BillingInterval.Yearly);

        SubscriptionResponse result = await CreateSut().Handle(new CancelPlanChangeCommand(), default);

        result.PendingBillingInterval.Should().BeNull();
        _db.Subscriptions.Single(s => s.StudioId == _studioId).PendingBillingInterval.Should().BeNull();
    }

    [Fact]
    public async Task Handle_NoPendingChange_ThrowsBusinessRuleViolation()
    {
        await SeedSubscription(pendingPlanId: null, stripeSubId: "sub_123");

        Func<Task> act = () => CreateSut().Handle(new CancelPlanChangeCommand(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*no pending plan change*");
    }

    [Fact]
    public async Task Handle_NoSubscription_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(new CancelPlanChangeCommand(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private async Task SeedSubscription(
        Guid? pendingPlanId, string? stripeSubId, BillingInterval? pendingBillingInterval = null)
    {
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = _studioId,
            PendingPlanId = pendingPlanId,
            PendingBillingInterval = pendingBillingInterval,
            Status = SubscriptionStatus.Active,
            StripeSubscriptionId = stripeSubId,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-20),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            GracePeriodEnd = DateTime.UtcNow.AddDays(-13),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
