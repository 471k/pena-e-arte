using System.Text.RegularExpressions;
using FluentAssertions;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>
/// The app's money rule is half away from zero (CurrencyCatalog.Round). Two billing figures used .NET's
/// default, half to even, which differs only at an exact midpoint. These tests sit on such midpoints.
/// </summary>
public class MoneyRoundingRuleTests
{
    private static Plan PlanWith(decimal? monthly, decimal? yearly)
    {
        Plan plan = new() { Name = "Solo" };
        if (monthly is decimal m)
            plan.Prices.Add(new PlanPrice { PlanId = plan.Id, Interval = BillingInterval.Monthly, Price = m });
        if (yearly is decimal y)
            plan.Prices.Add(new PlanPrice { PlanId = plan.Id, Interval = BillingInterval.Yearly, Price = y });
        return plan;
    }

    // ── ReferralRewardAmount ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// 100.38 / 12 = 8.365 exactly. Half to even gave 8.36 (6 is even); the money rule gives 8.37.
    /// </summary>
    [Fact]
    public void ReferralReward_FromAYearlyOnlyPlan_RoundsAHalfCentUp()
    {
        Plan plan = PlanWith(monthly: null, yearly: 100.38m);

        (100.38m / 12m).Should().Be(8.365m, "the case must sit exactly on the midpoint");
        Math.Round(8.365m, 2).Should().Be(8.36m, "this is what the old default mode returned");

        ReferralRewardAmount.OneMonthOf(plan).Should().Be(8.37m);
    }

    /// <summary>A midpoint whose kept digit is odd rounds the same way in both modes: unchanged.</summary>
    [Fact]
    public void ReferralReward_AtAMidpointThatBothModesRoundUp_IsUnchanged()
    {
        Plan plan = PlanWith(monthly: null, yearly: 100.50m);

        (100.50m / 12m).Should().Be(8.375m);

        ReferralRewardAmount.OneMonthOf(plan).Should().Be(8.38m);
    }

    [Theory]
    [InlineData(120.00, 10.00)]
    [InlineData(190.00, 15.83)]   // 15.8333…
    [InlineData(290.00, 24.17)]   // 24.1666…
    public void ReferralReward_AwayFromAMidpoint_IsOneTwelfthToTheCent(double yearly, double expected)
    {
        Plan plan = PlanWith(monthly: null, yearly: (decimal)yearly);

        ReferralRewardAmount.OneMonthOf(plan).Should().Be((decimal)expected);
    }

    [Fact]
    public void ReferralReward_UsesTheMonthlyPriceAsItIs_WhenThePlanHasOne()
    {
        Plan plan = PlanWith(monthly: 19m, yearly: 100.38m);

        ReferralRewardAmount.OneMonthOf(plan).Should().Be(19m);
    }

    [Fact]
    public void ReferralReward_IsZero_ForAPlanWithNoPrices()
    {
        ReferralRewardAmount.OneMonthOf(PlanWith(null, null)).Should().Be(0m);
    }

    // ── YearlySavingCalculator ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Monthly 8, yearly 79: the saving is 17, and 17 / 8 = 2.125 exactly. Half to even gave 2.12; the rule
    /// (and the frontend's own label, which uses Math.round) gives 2.13.
    /// </summary>
    [Fact]
    public void MonthsFree_AtAMidpoint_RoundsAwayFromZero()
    {
        (17m / 8m).Should().Be(2.125m, "the case must sit exactly on the midpoint");
        Math.Round(2.125m, 2).Should().Be(2.12m, "this is what the old default mode returned");

        YearlySavingCalculator.MonthsFree(monthly: 8m, yearly: 79m).Should().Be(2.13m);
    }

    [Theory]
    [InlineData(19, 190, 2.00)]     // the designed "2 months free"
    [InlineData(29, 290, 2.00)]
    [InlineData(19, 200, 1.47)]     // 28 / 19 = 1.4736…
    public void MonthsFree_AwayFromAMidpoint_IsUnchanged(double monthly, double yearly, double expected)
    {
        YearlySavingCalculator.MonthsFree((decimal)monthly, (decimal)yearly).Should().Be((decimal)expected);
    }

    [Theory]
    [InlineData(0, 100)]      // no monthly price
    [InlineData(10, 120)]     // no saving
    [InlineData(10, 130)]     // yearly costs more
    public void MonthsFree_IsNull_WhenThereIsNoSaving(double monthly, double yearly)
    {
        YearlySavingCalculator.MonthsFree((decimal)monthly, (decimal)yearly).Should().BeNull();
    }

    // ── Guard ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A new <c>Math.Round(</c> with no rounding mode is half to even. In the three production projects
    /// only these may stay: three Stripe amount conversions (Stripe is removed after W1 step 4, board W9)
    /// and two distances in kilometres, which are not money. Anything else must name its mode, or use
    /// CurrencyCatalog.Round for money.
    /// </summary>
    [Fact]
    public void NoNewDefaultModeRounding_InProductionCode()
    {
        Dictionary<string, int> allowed = new()
        {
            ["Pena_e_Arte.Application/Billing/YearlyRefundIssuer.cs"] = 1,
            ["Pena_e_Arte.Infrastructure/Services/StripeBillingService.cs"] = 1,
            ["Pena_e_Arte.Infrastructure/Services/StripeDiscountService.cs"] = 1,
            ["Pena_e_Arte.Application/Public/Queries/GetNearbyStudiosQuery.cs"] = 1,
            ["Pena_e_Arte.Application/Public/Queries/GetPortfolioFeedQuery.cs"] = 1,
        };

        string root = FindRepoRoot();
        Dictionary<string, int> found = [];
        foreach (string project in new[] { "Pena_e_Arte.Domain", "Pena_e_Arte.Application", "Pena_e_Arte.Infrastructure", "Pena_e_Arte.API" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(root, project), "*.cs", SearchOption.AllDirectories))
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/") || relative.Contains("/Migrations/")) continue;

                int count = CountDefaultModeRounds(File.ReadAllText(file));
                if (count > 0) found[relative] = count;
            }
        }

        found.Should().BeEquivalentTo(allowed,
            "a Math.Round without MidpointRounding rounds half to even; money uses CurrencyCatalog.Round");
    }

    /// <summary>Counts <c>Math.Round(…)</c> calls whose argument list does not name a MidpointRounding mode.</summary>
    private static int CountDefaultModeRounds(string source)
    {
        int count = 0;
        foreach (Match match in Regex.Matches(source, @"\bMath\.Round\("))
        {
            int depth = 1;
            int i = match.Index + match.Length;
            while (i < source.Length && depth > 0)
            {
                if (source[i] == '(') depth++;
                else if (source[i] == ')') depth--;
                i++;
            }

            string call = source[match.Index..i];
            if (!call.Contains("MidpointRounding.")) count++;
        }

        return count;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
