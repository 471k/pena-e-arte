using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence.Seed;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S2: the plan catalogue (12 standard since W2, + 12 launch offer since W1 S5a), the Billing:Provider switch and its
// startup check. W9 (9 Dec 2026): the switch's two values are Pok and None; Stripe is refused.
public class PokPlanCatalogAndSettingsTests
{
    [Fact]
    public void The_catalogue_has_the_12_standard_plans_with_the_decided_prices_and_no_founding_plan()
    {
        // W2: founding replaced by the launch offer, Phi 4 Dec (Q7). W1 S5a adds 12 offer plans (tested below).
        PokPlanCatalog.All.Should().HaveCount(24);
        PokPlanCatalog.All.Count(d => !d.IsLaunchOffer).Should().Be(12);
        PokPlanCatalog.All.Should().NotContain(d => d.IsFounding);

        (string Tier, decimal AllMonthly, decimal EurMonthly)[] expected =
        [
            ("Solo", 2000m, 22m),
            ("Studio", 4500m, 49m),
            ("Studio Plus", 9000m, 99m),
        ];
        foreach ((string tier, decimal allMonthly, decimal eurMonthly) in expected)
        {
            Amount(tier, BillingInterval.Monthly, "ALL", false).Should().Be(allMonthly);
            Amount(tier, BillingInterval.Yearly, "ALL", false).Should().Be(allMonthly * 10);
            Amount(tier, BillingInterval.Monthly, "EUR", false).Should().Be(eurMonthly);
            Amount(tier, BillingInterval.Yearly, "EUR", false).Should().Be(eurMonthly * 10);
            PokPlanCatalog.All.Count(d => d.Tier == tier && !d.IsLaunchOffer).Should().Be(4);
        }

        PokPlanCatalog.All.Should().OnlyContain(d => d.TotalCycles == null);
        PokPlanCatalog.All.Select(d => d.PlanId).Distinct().Should().BeEquivalentTo(
            [PokPlanCatalog.SoloPlanId, PokPlanCatalog.StudioPlanId, PokPlanCatalog.StudioPlusPlanId]);
        PokPlanCatalog.All.Should().OnlyContain(d => d.Frequency == (d.Interval == BillingInterval.Yearly ? "annually" : "monthly"));
        // POK minimums: 100 ALL, 1 EUR.
        PokPlanCatalog.All.Should().OnlyContain(d => d.Currency == "ALL" ? d.Amount >= 100m : d.Amount >= 1m);
    }

    [Fact]
    public void Core_tiers_are_matched_by_the_seeded_plan_ids_not_by_name()
    {
        PokPlanCatalog.SoloPlanId.Should().Be(DataSeeder.SoloPlanId);
        PokPlanCatalog.StudioPlanId.Should().Be(DataSeeder.StudioPlanId);
        PokPlanCatalog.StudioPlusPlanId.Should().Be(DataSeeder.StudioPlusPlanId);
    }

    [Fact]
    public void Provider_parsing_accepts_only_Pok_and_None()
    {
        BillingProviderSettings.ParseProvider("Pok").Should().Be(BillingProvider.Pok);
        BillingProviderSettings.ParseProvider(" none ").Should().Be(BillingProvider.None);
        BillingProviderSettings.ParseProvider("Stripe").Should().BeNull();
        BillingProviderSettings.ParseProvider(" stripe ").Should().BeNull();
        BillingProviderSettings.ParseProvider("").Should().BeNull();
        BillingProviderSettings.ParseProvider("0").Should().BeNull();
        BillingProviderSettings.ParseProvider("1").Should().BeNull();
        BillingProviderSettings.ParseProvider("Paypal").Should().BeNull();
    }

    // The default: a missing value is None in Development only. Anywhere else it is not valid, so an environment that
    // forgot the setting can't come up silently with no way to pay.
    [Theory]
    [InlineData(null, true, BillingProvider.None)]
    [InlineData("", true, BillingProvider.None)]
    [InlineData("   ", true, BillingProvider.None)]
    [InlineData(null, false, null)]
    [InlineData("", false, null)]
    [InlineData("Pok", false, BillingProvider.Pok)]
    [InlineData("None", false, BillingProvider.None)]
    [InlineData("Pok", true, BillingProvider.Pok)]
    [InlineData("Stripe", true, null)]
    [InlineData("Stripe", false, null)]
    public void Resolve_defaults_a_missing_value_to_None_only_in_Development(string? value, bool development, BillingProvider? expected)
    {
        BillingProviderSettings.Resolve(value, development).Should().Be(expected);
    }

    [Fact]
    public void The_settings_read_a_missing_value_as_None_in_Development_and_throw_anywhere_else()
    {
        Settings("", merchant: null, webhookBase: null, appBase: "", environmentName: "Development").Provider
            .Should().Be(BillingProvider.None);

        Func<BillingProvider> production = () => Settings("", merchant: null, webhookBase: null, appBase: "", environmentName: "Production").Provider;
        production.Should().Throw<InvalidOperationException>().WithMessage("*Billing:Provider is not set*");
    }

    [Fact]
    public void Urls_derive_from_the_hosts_the_environment_already_has()
    {
        BillingProviderSettings settings = Settings("Pok", "merchant-abc", webhookBase: "https://app.example.test/", appBase: "https://app.example.test");

        settings.Provider.Should().Be(BillingProvider.Pok);
        settings.WebhookUrl.Should().Be("https://app.example.test/api/v1/webhooks/pok/subscriptions");
        settings.RedirectUrl.Should().Be("https://app.example.test/billing/pok-return");
        settings.FailRedirectUrl.Should().Be("https://app.example.test/billing/pok-return?failed=1");
        settings.SecretsPathPrefix.Should().Be("platform/pok-merchants");
    }

    [Fact]
    public void Explicit_urls_win_for_a_tunnelled_local_run()
    {
        BillingProviderSettings settings = Settings("Pok", "merchant-abc", webhookBase: "https://app.example.test", appBase: "https://app.example.test",
            webhookUrl: "https://tunnel.example.test/api/v1/webhooks/pok/subscriptions", redirectUrl: "https://tunnel.example.test/billing/pok-return");

        settings.WebhookUrl.Should().Be("https://tunnel.example.test/api/v1/webhooks/pok/subscriptions");
        settings.RedirectUrl.Should().Be("https://tunnel.example.test/billing/pok-return");
    }

    [Fact]
    public void None_mode_starts_without_any_POK_setting()
    {
        BillingProviderStartupCheck.Problems(Settings("None", merchant: null, webhookBase: null, appBase: "")).Should().BeEmpty();
    }

    // The staging case: runs as Production, no POK platform key. It must boot.
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Startup_with_None_passes_in_every_environment_with_no_POK_setting(string environmentName)
    {
        Action act = () => BillingProviderStartupCheck.Ensure(Host("None", environmentName));

        act.Should().NotThrow();
    }

    [Fact]
    public void Startup_with_no_value_passes_in_Development_as_None()
    {
        Action act = () => BillingProviderStartupCheck.Ensure(Host(null, "Development"));

        act.Should().NotThrow();
    }

    // The production case: a missing value is refused, and the message names both valid values.
    [Theory]
    [InlineData("Production", null)]
    [InlineData("Production", "")]
    [InlineData("Staging", null)]
    [InlineData("Testing", null)]
    public void Startup_with_no_value_is_refused_outside_Development_naming_the_two_valid_values(string environmentName, string? value)
    {
        Action act = () => BillingProviderStartupCheck.Ensure(Host(value, environmentName));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Billing:Provider is not set. Set it to 'Pok' (*) or 'None' (*).");
    }

    // "Stripe" was a valid value until W9. It is refused in every environment, Development included, and the message
    // names the two valid values and says why.
    [Theory]
    [InlineData("Stripe", "Production")]
    [InlineData("stripe", "Production")]
    [InlineData("Stripe", "Development")]
    [InlineData("Paypal", "Production")]
    public void Startup_with_Stripe_or_any_other_text_is_refused_naming_the_two_valid_values(string value, string environmentName)
    {
        Action act = () => BillingProviderStartupCheck.Ensure(Host(value, environmentName));

        string message = act.Should().Throw<InvalidOperationException>().Which.Message;
        message.Should().StartWith("Billing:Provider has a value that is not valid.");
        message.Should().Contain("'Pok'").And.Contain("'None'").And.Contain("Stripe billing was removed.");
        message.Should().NotContain("Paypal", "the refused text is not echoed");
    }

    [Fact]
    public void Startup_with_Pok_and_incomplete_settings_is_refused_naming_the_keys()
    {
        Action act = () => BillingProviderStartupCheck.Ensure(Host("Pok", "Production"));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Billing:Provider is Pok but the POK Subscriptions settings are incomplete:*PokSubscriptions:ActiveMerchantId is empty*");
    }

    [Fact]
    public void Pok_mode_without_a_merchant_or_with_localhost_urls_is_refused_naming_keys_not_values()
    {
        List<string> problems = BillingProviderStartupCheck.Problems(
            Settings("Pok", merchant: null, webhookBase: null, appBase: "http://localhost:5173"));

        problems.Should().Contain(p => p.Contains("PokSubscriptions:ActiveMerchantId"));
        problems.Should().Contain(p => p.Contains("PokSubscriptions:WebhookUrl"));
        problems.Should().Contain(p => p.Contains("PokSubscriptions:RedirectUrl"));
        problems.Should().Contain(p => p.Contains("PokSubscriptions:FailRedirectUrl"));
        string.Join(" ", problems).Should().NotContain("localhost:5173");
    }

    [Fact]
    public void Pok_mode_fully_configured_passes()
    {
        BillingProviderStartupCheck.Problems(
            Settings("Pok", "merchant-abc", webhookBase: "https://app.example.test", appBase: "https://app.example.test")).Should().BeEmpty();
    }

    /// <summary>What <see cref="BillingProviderStartupCheck.Ensure"/> resolves at startup: configuration, the host
    /// environment and the settings built from the same value.</summary>
    private static IServiceProvider Host(string? provider, string environmentName)
    {
        Dictionary<string, string?> values = [];
        if (provider is not null)
            values["Billing:Provider"] = provider;
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
        services.AddSingleton(HostEnvironment(environmentName));
        services.AddSingleton<IBillingProviderSettings>(
            Settings(provider ?? string.Empty, merchant: null, webhookBase: null, appBase: string.Empty, environmentName: environmentName));
        return services.BuildServiceProvider();
    }

    private static IHostEnvironment HostEnvironment(string environmentName)
    {
        IHostEnvironment environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(environmentName);
        return environment;
    }

    private static decimal Amount(string tier, BillingInterval interval, string currency, bool founding, bool launchOffer = false) =>
        PokPlanCatalog.All.Single(d => d.Tier == tier && d.Interval == interval && d.Currency == currency && d.IsFounding == founding
            && d.IsLaunchOffer == launchOffer).Amount;

    private static BillingProviderSettings Settings(
        string provider, string? merchant, string? webhookBase, string appBase,
        string? webhookUrl = null, string? redirectUrl = null, string environmentName = "Production")
    {
        IAppSettings app = Substitute.For<IAppSettings>();
        app.BaseUrl.Returns(appBase);
        return new BillingProviderSettings(
            Options.Create(new BillingOptions { Provider = provider }),
            Options.Create(new PokSubscriptionOptions { ActiveMerchantId = merchant, WebhookUrl = webhookUrl, RedirectUrl = redirectUrl }),
            Options.Create(new PokOptions { WebhookCallbackBaseUrl = webhookBase }),
            app,
            HostEnvironment(environmentName));
    }
}
