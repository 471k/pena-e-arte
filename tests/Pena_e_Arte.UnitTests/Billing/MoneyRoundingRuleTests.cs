using System.Text.RegularExpressions;
using FluentAssertions;
using Pena_e_Arte.Application.Billing;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>
/// The app's money rule is half away from zero (CurrencyCatalog.Round). A billing figure used .NET's
/// default, half to even, which differs only at an exact midpoint. These tests sit on such midpoints.
/// W9 (9 Dec 2026): the referral reward amount (a Stripe coupon's value) went with Stripe billing, and so did its tests.
/// </summary>
public class MoneyRoundingRuleTests
{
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
    /// A new <c>Math.Round(</c> with no rounding mode is half to even. In the production projects only these
    /// may stay: two distances in kilometres, which are not money (the three Stripe amount conversions went with
    /// Stripe billing, W9). Anything else must name its mode, or use CurrencyCatalog.Round for money.
    /// </summary>
    [Fact]
    public void NoNewDefaultModeRounding_InProductionCode()
    {
        Dictionary<string, int> allowed = new()
        {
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
