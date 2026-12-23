using System.Text.Json;
using FluentAssertions;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>CASH-PLANS: the month a recorded payment pays for. The cases are shared with the admin's form
/// (<c>manualPaymentPeriod.test.ts</c>), so the date it shows is the date that is saved.</summary>
public class ManualPaymentPeriodTests
{
    public sealed record Case(
        string Name, string? Status, string? BilledBy, DateTime? PeriodEnd, string Plan, bool PaidPlan, DateTime PaidAt,
        bool Renewal, DateTime Start, DateTime End);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static List<Case> Cases() => JsonSerializer.Deserialize<List<Case>>(
        File.ReadAllText(Path.Combine(FindRepoRoot(), "tests", "Shared", "manual-payment-periods.json")), Json)!;

    public static TheoryData<string> Names() => new(Cases().Select(c => c.Name));

    [Theory]
    [MemberData(nameof(Names))]
    public void For_FollowsTheSharedTable(string name)
    {
        Case c = Cases().Single(x => x.Name == name);
        Guid planId = Guid.NewGuid();
        Subscription? current = c.Status is null ? null : new Subscription
        {
            PlanId = c.Plan == "same" ? planId : Guid.NewGuid(),
            Status = Enum.Parse<SubscriptionStatus>(c.Status),
            CurrentPeriodEnd = c.PeriodEnd!.Value,
            BilledUnitAmount = c.BilledBy is null ? 0m : 49m,
            BilledCurrency = "eur",
        };
        if (current is not null)
            PokSubscriptionStates.BilledBy(current, plan: null).Should().Be(c.BilledBy, "the table describes a row that exists");

        ManualPaymentPeriod.Month month = ManualPaymentPeriod.For(current, c.BilledBy, planId, c.PaidPlan, c.PaidAt);

        month.Should().Be(new ManualPaymentPeriod.Month(c.Renewal, c.Start, c.End));
    }

    // ---- read back from the ledger, for the invoice ----

    private const string Manual = nameof(ActivateSubscriptionManuallyHandler);
    private static readonly DateTime T0 = new(2031, 1, 10, 9, 0, 0, DateTimeKind.Utc);
    private readonly Guid _subscription = Guid.NewGuid();
    private readonly Guid _pro = Guid.NewGuid();

    private SubscriptionRevenueEvent Row(
        DateTime at, decimal before, decimal after, Guid? planId = null, string source = Manual, Guid? subscription = null) => new()
        {
            SubscriptionId = subscription ?? _subscription,
            OccurredAt = at,
            PlanId = planId ?? _pro,
            MrrBefore = before,
            MrrAfter = after,
            Source = source,
        };

    [Fact]
    public void StartsOf_EachRenewalStartsWhereTheLastMonthEnded()
    {
        SubscriptionRevenueEvent first = Row(T0, 0m, 49m);
        SubscriptionRevenueEvent early = Row(T0.AddDays(20), 49m, 49m);
        SubscriptionRevenueEvent late = Row(T0.AddMonths(2).AddDays(3), 49m, 49m);
        SubscriptionRevenueEvent muchTooLate = Row(T0.AddMonths(5), 49m, 49m);

        Dictionary<Guid, DateTime> starts = ManualPaymentPeriod.StartsOf([late, muchTooLate, first, early], Manual);

        starts.Should().Equal(new Dictionary<Guid, DateTime>
        {
            [first.Id] = T0,
            [early.Id] = T0.AddMonths(1),
            [late.Id] = T0.AddMonths(2),
            [muchTooLate.Id] = T0.AddMonths(5),
        });
    }

    [Fact]
    public void StartsOf_AnotherPlan_AnEndInBetween_OrAnotherSubscription_StartsWithItsOwnPayment()
    {
        SubscriptionRevenueEvent first = Row(T0, 0m, 49m);
        SubscriptionRevenueEvent otherPlan = Row(T0.AddDays(5), 49m, 79m, planId: Guid.NewGuid());
        SubscriptionRevenueEvent ended = Row(T0.AddDays(6), 79m, 0m, source: "SubscriptionLifecycleSweepJob");
        SubscriptionRevenueEvent back = Row(T0.AddDays(7), 0m, 49m);
        SubscriptionRevenueEvent elsewhere = Row(T0.AddDays(8), 49m, 49m, subscription: Guid.NewGuid());

        Dictionary<Guid, DateTime> starts = ManualPaymentPeriod.StartsOf([first, otherPlan, ended, back, elsewhere], Manual);

        starts.Should().Equal(new Dictionary<Guid, DateTime>
        {
            [first.Id] = first.OccurredAt,
            [otherPlan.Id] = otherPlan.OccurredAt,
            [back.Id] = back.OccurredAt,
            [elsewhere.Id] = elsewhere.OccurredAt,
        });
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
