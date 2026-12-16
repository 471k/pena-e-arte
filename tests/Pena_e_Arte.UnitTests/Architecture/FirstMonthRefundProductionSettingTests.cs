using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Xunit;

namespace Pena_e_Arte.UnitTests.Architecture;

/// <summary>
/// RUN16 Phase 5: the first-month refund (HN4, Terms clause 8A) is switched on in production by one line in the production
/// overlay. This reads that line, so the switch the API gets in production is the one the tests use
/// (<see cref="ProductionSwitch"/>, used by <c>PokFirstMonthRefundTests</c> for clause 8A's yearly limit).
/// </summary>
public class FirstMonthRefundProductionSettingTests
{
    [Fact]
    public void Production_turns_the_first_month_refund_on()
    {
        ReadProductionValue().Should().Be("true", "counsel's conditions for 8A are met (RUN16)");
        ProductionSwitch().Enabled.Should().BeTrue();
    }

    [Fact]
    public void Without_the_line_the_switch_stays_off()
    {
        IFirstMonthRefund unset = new FirstMonthRefund(Options.Create(new FirstMonthRefundSettings()));

        unset.Enabled.Should().BeFalse("appsettings.json keeps it off in every other environment");
    }

    /// <summary>The switch as production configures it.</summary>
    public static IFirstMonthRefund ProductionSwitch() =>
        new FirstMonthRefund(Options.Create(new FirstMonthRefundSettings { Enabled = bool.Parse(ReadProductionValue()) }));

    private static string ReadProductionValue()
    {
        string path = Path.Combine(FindRepoRoot(), "k8s", "overlays", "production", "api-config-patch.yaml");
        Match match = Regex.Match(File.ReadAllText(path), @"^\s{2}Billing__FirstMonthRefund__Enabled:\s*""([^""]+)""",
            RegexOptions.Multiline);
        match.Success.Should().BeTrue("the production overlay should set Billing__FirstMonthRefund__Enabled");
        return match.Groups[1].Value;
    }

    private static string FindRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Pena_e_Arte.Application")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repo root not found.");
    }
}
