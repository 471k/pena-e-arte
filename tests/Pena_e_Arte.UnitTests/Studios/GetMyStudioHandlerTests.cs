using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

public class GetMyStudioHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();

    private GetMyStudioHandler CreateSut() => new(_db, _tenant);

    private async Task<Studio> SeedStudioAsync()
    {
        Studio studio = new()
        {
            Name = "Test",
            Slug = "test",
            City = "Tirana",
            CountryCode = "AL",
            Currency = "ALL",
            IsActive = true,
        };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        _tenant.StudioId.Returns(studio.Id);
        return studio;
    }

    [Fact]
    public async Task Handle_NoMoneyMoved_CurrencyNotLocked()
    {
        await SeedStudioAsync();

        StudioResponse result = await CreateSut().Handle(new GetMyStudioQuery(), default);

        result.CurrencyLocked.Should().BeFalse();
        result.Currency.Should().Be("ALL");
        result.CountryCode.Should().Be("AL");
    }

    [Fact]
    public async Task Handle_AfterFirstPayment_CurrencyLocked()
    {
        Studio studio = await SeedStudioAsync();
        _db.Payments.Add(new Payment
        {
            StudioId = studio.Id,
            AppointmentId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            Amount = 50m,
            Currency = "ALL",
            Status = PaymentStatus.Paid,
        });
        await _db.SaveChangesAsync();

        StudioResponse result = await CreateSut().Handle(new GetMyStudioQuery(), default);

        result.CurrencyLocked.Should().BeTrue();
    }
    // W1 S3: the owner's banner follows the middleware's rule, so it never shows "keeps working" to a blocked studio.
    [Theory]
    [InlineData("poksub-1", null, 22, true)]
    [InlineData("poksub-1", "sub_stripe_ended", 22, true)]   // rulings §2: an old Stripe id doesn't matter
    [InlineData("poksub-1", "sub_stripe_1", 25, false)]      // Stripe bills another price; the POK checkout is pending
    [InlineData("poksub-1", null, 25, false)]                // not billed on the POK plan row
    [InlineData(null, "sub_stripe_1", 22, false)]
    [InlineData(null, null, 22, false)]
    public async Task Handle_PastDueKeepsAccess_OnlyWhenBilledOnTheStoredPokPlan(string? pokId, string? stripeId, int billedAmount, bool expected)
    {
        Studio studio = await SeedStudioAsync();
        Guid planId = Guid.NewGuid();
        PokSubscriptionPlan pokPlan = new()
        {
            PlanId = planId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "EUR",
            Amount = 22m,
            PokPlanId = "pokplan-solo-eur-m",
            PokMerchantId = "merchant-0001",
        };
        _db.PokSubscriptionPlans.Add(pokPlan);
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.PastDue,
            PastDueSince = DateTime.UtcNow.AddDays(-1),
            PokSubscriptionId = pokId,
            PokSubscriptionPlanId = pokId is null ? null : pokPlan.Id,
            StripeSubscriptionId = stripeId,
            PlanId = planId,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = billedAmount,
            BilledCurrency = "eur",
        });
        await _db.SaveChangesAsync();

        StudioResponse result = await CreateSut().Handle(new GetMyStudioQuery(), default);

        result.PastDueKeepsAccess.Should().Be(expected);
    }
}
