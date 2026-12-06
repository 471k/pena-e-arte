using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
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
// startup check.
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
    public void Provider_parsing_accepts_only_Stripe_and_Pok()
    {
        BillingProviderSettings.ParseProvider("Pok").Should().Be(BillingProvider.Pok);
        BillingProviderSettings.ParseProvider(" stripe ").Should().Be(BillingProvider.Stripe);
        BillingProviderSettings.ParseProvider("").Should().BeNull();
        BillingProviderSettings.ParseProvider("1").Should().BeNull();
        BillingProviderSettings.ParseProvider("Paypal").Should().BeNull();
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
    public void Stripe_mode_starts_without_any_POK_setting()
    {
        BillingProviderStartupCheck.Problems(Settings("Stripe", merchant: null, webhookBase: null, appBase: "")).Should().BeEmpty();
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

    [Fact]
    public void An_unknown_provider_value_refuses_to_start()
    {
        ServiceCollection services = new();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Billing:Provider"] = "Paypal" }).Build());

        Action act = () => BillingProviderStartupCheck.Ensure(services.BuildServiceProvider());

        act.Should().Throw<InvalidOperationException>().WithMessage("*Billing:Provider*");
    }

    private static decimal Amount(string tier, BillingInterval interval, string currency, bool founding, bool launchOffer = false) =>
        PokPlanCatalog.All.Single(d => d.Tier == tier && d.Interval == interval && d.Currency == currency && d.IsFounding == founding
            && d.IsLaunchOffer == launchOffer).Amount;

    private static BillingProviderSettings Settings(
        string provider, string? merchant, string? webhookBase, string appBase,
        string? webhookUrl = null, string? redirectUrl = null)
    {
        IAppSettings app = Substitute.For<IAppSettings>();
        app.BaseUrl.Returns(appBase);
        return new BillingProviderSettings(
            Options.Create(new BillingOptions { Provider = provider }),
            Options.Create(new PokSubscriptionOptions { ActiveMerchantId = merchant, WebhookUrl = webhookUrl, RedirectUrl = redirectUrl }),
            Options.Create(new PokOptions { WebhookCallbackBaseUrl = webhookBase }),
            app);
    }
}
