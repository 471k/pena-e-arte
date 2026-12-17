using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>Shared seed data for the W1 S2 checkout and activation tests.</summary>
internal static class PokCheckoutTestData
{
    public const string Merchant = "merchant-test";
    public static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
    public static DateTime UtcNow => Now.UtcDateTime;

    /// <summary>A studio (currency as given) with a trialing subscription, plus the Solo monthly ALL/EUR plan rows. RUN17: with
    /// complete business details for the tax invoice unless <paramref name="withBillingDetails"/> is false.</summary>
    public static (Studio Studio, Subscription Subscription, PokSubscriptionPlan SoloAll, PokSubscriptionPlan SoloEur) Seed(
        FakeDbContext db, string currency = "ALL", Action<Subscription>? shape = null, bool withBillingDetails = true)
    {
        Studio studio = new() { Id = Guid.NewGuid(), Name = "Test studio", Slug = $"s-{Guid.NewGuid():N}", Currency = currency };
        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = UtcNow.AddDays(10),
            CurrentPeriodEnd = UtcNow.AddDays(10),
            GracePeriodEnd = UtcNow.AddDays(17),
        };
        shape?.Invoke(subscription);
        PokSubscriptionPlan soloAll = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 2000m, "pokplan-solo-all-m");
        PokSubscriptionPlan soloEur = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 22m, "pokplan-solo-eur-m");
        PokSubscriptionPlan founding = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 1500m, "pokplan-solo-founding");
        founding.IsFounding = true;
        founding.TotalCycles = 12;

        db.Studios.Add(studio);
        if (withBillingDetails)
            db.StudioBillingDetails.Add(BillingDetailsTestData.Complete(studio.Id));
        db.Subscriptions.Add(subscription);
        db.PokSubscriptionPlans.AddRange(soloAll, soloEur, founding);
        db.SaveChanges();
        db.ChangeTracker.Clear();
        return (studio, subscription, soloAll, soloEur);
    }

    public static PokSubscriptionPlan PlanRow(Guid planId, BillingInterval interval, string currency, decimal amount, string pokPlanId) => new()
    {
        PlanId = planId,
        BillingInterval = interval,
        Currency = currency,
        Amount = amount,
        PokMerchantId = Merchant,
        PokPlanId = pokPlanId,
        WebhookSecretPath = $"platform/pok-merchants/{Merchant}/plans/{pokPlanId}",
        IsActive = true,
        CreatedAt = UtcNow,
    };

    public static PokSubscriptionInfo PokSub(string id, string status, int cycles = 0, string? confirmUrl = null) => new(
        id, "pokplan-solo-all-m", status, null,
        status == "active" ? UtcNow : null,
        status == "active" ? UtcNow.AddMonths(1) : null,
        status == "active" ? UtcNow.AddMonths(1) : null,
        null, cycles, false, null, null, confirmUrl);
}
