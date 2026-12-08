using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>W5: the owner's cancellation email for a cash/transfer plan says access lasts until the period end and
/// that the studio then moves to the Free plan; every other cancellation keeps its copy, without the Free line.</summary>
public class SendSubscriptionCancelledNotificationHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private string? _sentBody;

    public SendSubscriptionCancelledNotificationHandlerTests() =>
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Do<string>(b => _sentBody = b),
            Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

    [Fact]
    public async Task CashPlanCancelledAtPeriodEnd_SaysAccessLastsUntilTheDate_ThenTheFreePlan()
    {
        Guid subscriptionId = await SeedAsync();
        DateTime periodEnd = new(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc);

        await Sut().Handle(new SendSubscriptionCancelledNotificationCommand(
            subscriptionId, 0m, null, SubscriptionStatus.Active, periodEnd, MovesToFreeAfter: true), default);

        _sentBody.Should().Contain("You'll have access until").And.Contain("31 December 2026");
        _sentBody.Should().Contain("your studio moves to the Free plan");
        _sentBody.Should().NotContain("refund");
    }

    [Fact]
    public async Task OtherCancellations_DoNotMentionTheFreePlan()
    {
        Guid subscriptionId = await SeedAsync();

        await Sut().Handle(new SendSubscriptionCancelledNotificationCommand(
            subscriptionId, 0m, null, SubscriptionStatus.Active, new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc)), default);

        _sentBody.Should().Contain("31 December 2026");
        _sentBody.Should().NotContain("Free plan");
    }

    private SendSubscriptionCancelledNotificationHandler Sut() =>
        new(_db, _notifications, NullLogger<SendSubscriptionCancelledNotificationHandler>.Instance);

    private async Task<Guid> SeedAsync()
    {
        Studio studio = new() { Name = "W5 Studio", Slug = "w5-studio", City = "Tirane", OwnerEmail = "owner@example.test" };
        _db.Studios.Add(studio);
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Active,
            BillingInterval = BillingInterval.Monthly,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            GracePeriodEnd = DateTime.UtcNow.AddDays(-13),
        };
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return subscription.Id;
    }
}
