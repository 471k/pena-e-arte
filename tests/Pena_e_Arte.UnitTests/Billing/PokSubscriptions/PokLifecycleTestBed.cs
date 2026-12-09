using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>
/// Shared seed and substitutes for the W1 S3 lifecycle tests: a studio billed by card through POK (EUR, so the revenue
/// ledger counts it), the Free and Solo plans, and the POK plan rows (monthly and yearly).
/// </summary>
internal sealed class PokLifecycleTestBed
{
    public const string PokId = "poksub-live-0001";
    public const string OwnerEmail = "owner@example.test";

    /// <summary>#596 (e): arm it to make one save fail (unarmed by default).</summary>
    public readonly FailingSaveInterceptor SaveFault = new();
    public readonly FakeDbContext Db;
    public readonly IPokSubscriptionClient Pok = Substitute.For<IPokSubscriptionClient>();
    public readonly INotificationService Notifications = Substitute.For<INotificationService>();
    public readonly ISubscriptionAccessService Access = Substitute.For<ISubscriptionAccessService>();
    public readonly IJobScheduler Jobs = Substitute.For<IJobScheduler>();
    public readonly FixedTimeProvider Clock = new(Now);

    public PokLifecycleTestBed() => Db = FakeDbContext.CreateWith(SaveFault);

    public Guid FreePlanId { get; } = Guid.NewGuid();
    public Studio Studio { get; private set; } = null!;
    public PokSubscriptionPlan SoloEurMonthly { get; private set; } = null!;
    public PokSubscriptionPlan SoloEurYearly { get; private set; } = null!;

    public PokSubscriptionSync Sync() => new(Db, Access, Notifications, Clock, NullLogger<PokSubscriptionSync>.Instance);

    /// <summary>W1 S4a: the POK-first cancel over this bed's POK substitute and sync.</summary>
    /// <summary>Billing:Provider = Pok, the mode this bed's handlers run in. A test of None mode swaps it
    /// (<c>Settings.Provider.Returns(BillingProvider.None)</c>) before it builds its handler.</summary>
    public readonly IBillingProviderSettings Settings = TestPokCancellation.PokMode();

    public PokCancellation Cancellation() => new(Db, Pok, Sync(), Notifications, Settings, NullLogger<PokCancellation>.Instance);

    /// <summary>W1 S4b: a succeeded POK charge on the subscription (the refund's invoice), saved.</summary>
    public SubscriptionInvoicePayment SeedCharge(decimal amount, DateTime? periodStart, decimal? monthlyReference, string id = "chg-0001")
    {
        Subscription subscription = Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == Studio.Id);
        SubscriptionInvoicePayment charge = new()
        {
            SubscriptionId = subscription.Id,
            StudioId = Studio.Id,
            PokChargeId = id,
            AmountPaid = amount,
            Currency = "eur",
            PaidAt = periodStart ?? UtcNow.AddDays(-1),
            PeriodStart = periodStart,
            MonthlyReferencePrice = monthlyReference,
        };
        Db.SubscriptionInvoicePayments.Add(charge);
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        return charge;
    }

    public ProcessPokSubscriptionEventHandler Process() => new(
        Db, Pok, Sync(), Notifications, Clock, Upgrades(), NullLogger<ProcessPokSubscriptionEventHandler>.Instance);

    /// <summary>W1 S4c: the upgrade completion on this bed (its POK, clock, jobs, access and notifications).</summary>
    public PokUpgradeCompletion Upgrades() => new(
        Db, Pok, Cancellation(), Access, Jobs, Clock, NullLogger<PokUpgradeCompletion>.Instance);

    /// <summary>S4-auto: the switch <c>PokSubscriptions:SavedCardPlanChangeEnabled</c>, as given.</summary>
    public ISavedCardPlanChange SavedCard(bool enabled)
    {
        ISavedCardPlanChange savedCard = Substitute.For<ISavedCardPlanChange>();
        savedCard.Enabled.Returns(enabled);
        return savedCard;
    }

    /// <summary>S4-auto: the saved-card upgrade on this bed (its POK, clock, notifications and upgrade completion).</summary>
    public PokSavedCardUpgrade SavedCardUpgrade(IBillingProviderSettings settings, ILaunchOffer launchOffer) => new(
        Db, Pok, settings, launchOffer, Upgrades(), Notifications, Clock, NullLogger<PokSavedCardUpgrade>.Instance);

    /// <summary>The studio, paying Solo monthly EUR 22 through POK, Active until 10 days from now (shape to change it).</summary>
    public Subscription SeedBilled(Action<Subscription>? shape = null, bool yearly = false)
    {
        Db.Plans.Add(new Plan { Id = FreePlanId, Name = "Free" });
        Db.Plans.Add(new Plan { Id = PokPlanCatalog.SoloPlanId, Name = "Solo" });
        (Studio studio, _, _, PokSubscriptionPlan soloEur) = Seed(Db, "EUR");
        SoloEurMonthly = soloEur;
        SoloEurYearly = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Yearly, "EUR", 220m, "pokplan-solo-eur-y");
        Db.PokSubscriptionPlans.Add(SoloEurYearly);
        Studio = Db.Studios.Single(s => s.Id == studio.Id);
        Studio.OwnerEmail = OwnerEmail;

        PokSubscriptionPlan plan = yearly ? SoloEurYearly : SoloEurMonthly;
        Subscription subscription = Db.Subscriptions.Single(s => s.StudioId == studio.Id);
        subscription.PokSubscriptionId = PokId;
        subscription.PokMerchantId = Merchant;
        subscription.PokSubscriptionPlanId = plan.Id;
        subscription.PlanId = plan.PlanId;
        subscription.BillingInterval = plan.BillingInterval;
        subscription.BilledUnitAmount = plan.Amount;
        subscription.BilledQuantity = 1;
        subscription.BilledCurrency = "eur";
        subscription.Status = SubscriptionStatus.Active;
        subscription.TrialExpiresAt = null;
        subscription.CurrentPeriodEnd = UtcNow.AddDays(10);
        shape?.Invoke(subscription);
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        return subscription;
    }

    /// <summary>The studio still trialing, with an open POK checkout (never activated).</summary>
    public Subscription SeedCheckoutOnly() => SeedBilled(s =>
    {
        s.Status = SubscriptionStatus.Trialing;
        s.TrialExpiresAt = UtcNow.AddDays(5);
        s.PlanId = null;
        s.BilledUnitAmount = null;
        s.BilledCurrency = null;
    });

    public static PokSubscriptionInfo Info(
        string status, int cycles = 1, DateTime? periodEnd = null, bool cancelAtPeriodEnd = false, string? externalId = null,
        string id = PokId) => new(
        id, "pokplan-solo-eur-m", status, externalId,
        status is "pending" ? null : UtcNow.AddDays(-20),
        status is "pending" ? null : periodEnd ?? UtcNow.AddDays(10),
        status is "pending" ? null : periodEnd ?? UtcNow.AddDays(10),
        null, cycles, cancelAtPeriodEnd, null, null, null);

    public void PokSays(PokSubscriptionInfo info) =>
        Pok.GetSubscriptionAsync(Merchant, info.Id, Arg.Any<CancellationToken>()).Returns(info);

    public PokSubscriptionEvent StoreEvent(string type, string? status = "active", string rawBody = "{}", string? eventId = null,
        string pokPlanId = "pokplan-solo-eur-m", DateTime? createdAt = null, string pokSubscriptionId = PokId)
    {
        PokSubscriptionEvent stored = new()
        {
            EventId = eventId ?? $"evt-{Guid.NewGuid():N}",
            EventType = type,
            PokSubscriptionId = pokSubscriptionId,
            PokPlanId = pokPlanId,
            SubscriptionStatus = status,
            EventCreatedAt = createdAt ?? UtcNow.AddMinutes(-5),
            ReceivedAt = UtcNow,
            RawBody = rawBody,
        };
        Db.PokSubscriptionEvents.Add(stored);
        Db.SaveChanges();
        Db.ChangeTracker.Clear();
        return stored;
    }

    public async Task RunAsync(PokSubscriptionEvent stored)
    {
        await Process().Handle(new ProcessPokSubscriptionEventCommand(stored.Id), default);
        Db.ChangeTracker.Clear();
    }

    public static string ChargedBody(string? chargeId, decimal amount = 22m, string status = "succeeded", string currency = "EUR")
    {
        string id = chargeId is null ? "" : "\"id\":\"" + chargeId + "\",";
        return "{\"id\":\"evt\",\"type\":\"subscription.charged\",\"createdAt\":\"2026-12-03T11:55:00Z\","
            + "\"data\":{\"subscription\":{\"id\":\"" + PokId + "\",\"planId\":\"pokplan-solo-eur-m\",\"status\":\"active\","
            + "\"currentPeriodStart\":\"2026-12-03T11:00:00Z\",\"currentPeriodEnd\":\"2027-01-03T11:00:00Z\"},"
            + "\"charge\":{" + id + "\"status\":\"" + status + "\",\"amount\":"
            + amount.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + ",\"currencyCode\":\"" + currency + "\",\"attemptNumber\":1,\"failureReason\":null}}}";
    }
}
