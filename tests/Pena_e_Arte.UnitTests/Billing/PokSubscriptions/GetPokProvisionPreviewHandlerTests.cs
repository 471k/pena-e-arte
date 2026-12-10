using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>HLP (RUN6): the Provision confirmation counts only the plans the run would really create; a missing plan
/// POK already has (DUP1's reuse rule) is "link". Read only.</summary>
public class GetPokProvisionPreviewHandlerTests
{
    private const string Merchant = "merchant-test";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly IBillingProviderSettings _settings = PokTestSettings.Pok(Merchant);
    private readonly List<PokPlanInfo> _onPok = [];

    public GetPokProvisionPreviewHandlerTests()
    {
        _pok.ListActivePlansAsync(Merchant, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<PokPlanInfo>)_onPok.ToList());
    }

    private GetPokProvisionPreviewHandler Sut() => new(_db, _pok, _settings);

    private static PokPlanInfo OnPok(PokPlanDefinition d, string id, string? webhookUrl = null) =>
        new(id, d.Name, d.Amount, d.Currency, d.Frequency, d.TotalCycles, IsActive: true, HasSubscriptions: false,
            webhookUrl ?? PokTestSettings.WebhookUrl, new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc));

    private void Record(PokPlanDefinition d, string pokPlanId)
    {
        _db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
        {
            PlanId = d.PlanId,
            BillingInterval = d.Interval,
            Currency = d.Currency,
            Amount = d.Amount,
            TotalCycles = d.TotalCycles,
            IsFounding = d.IsFounding,
            IsLaunchOffer = d.IsLaunchOffer,
            PokMerchantId = Merchant,
            PokPlanId = pokPlanId,
            WebhookSecretPath = "p",
            IsActive = true,
        });
        _db.SaveChanges();
    }

    [Fact]
    public async Task Nothing_recorded_and_nothing_on_POK_means_every_catalogue_plan_will_be_created()
    {
        PokProvisionPreviewResponse result = await Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        result.ToCreate.Should().Be(PokPlanCatalog.All.Count);
        result.ToLink.Should().Be(0);
        result.Items.Should().OnlyContain(i => i.Action == "create" && i.PokPlanIdPrefix == null);
    }

    [Fact]
    public async Task A_missing_plan_POK_already_has_is_listed_as_link_not_counted_as_created()
    {
        PokPlanDefinition reused = PokPlanCatalog.All[0];
        _onPok.Add(OnPok(reused, "pokplan-reuse-12345"));
        // Same shape but another environment's webhook URL: not reusable, so it is created.
        PokPlanDefinition other = PokPlanCatalog.All[1];
        _onPok.Add(OnPok(other, "pokplan-other-env-1", "https://other.example.test/webhook"));

        PokProvisionPreviewResponse result = await Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        result.ToLink.Should().Be(1);
        result.ToCreate.Should().Be(PokPlanCatalog.All.Count - 1);
        PokProvisionPreviewItemResponse link = result.Items.Single(i => i.Action == "link");
        link.Name.Should().Be(reused.Name);
        link.Currency.Should().Be(reused.Currency);
        link.PokPlanIdPrefix.Should().Be(PokIds.Prefix("pokplan-reuse-12345"));
        result.Items.Single(i => i.Name == other.Name && i.Currency == other.Currency && i.Interval == other.Interval.ToString()
            && i.IsLaunchOffer == other.IsLaunchOffer).Action.Should().Be("create");
    }

    [Fact]
    public async Task Recorded_plans_are_not_listed_and_a_POK_plan_already_recorded_is_never_linked_again()
    {
        PokPlanDefinition recorded = PokPlanCatalog.All[0];
        Record(recorded, "pokplan-recorded-001");
        // The recorded plan is on POK too; a second catalogue plan of the same shape doesn't exist, so it can't be linked.
        _onPok.Add(OnPok(recorded, "pokplan-recorded-001"));

        PokProvisionPreviewResponse result = await Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        result.Items.Should().HaveCount(PokPlanCatalog.All.Count - 1);
        result.ToLink.Should().Be(0);
        result.ToCreate.Should().Be(PokPlanCatalog.All.Count - 1);
    }

    [Fact]
    public async Task Nothing_missing_means_zero_and_POK_is_not_asked()
    {
        int i = 0;
        foreach (PokPlanDefinition d in PokPlanCatalog.All)
            Record(d, $"pokplan-{++i:D4}-recorded");

        PokProvisionPreviewResponse result = await Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        result.ToCreate.Should().Be(0);
        result.ToLink.Should().Be(0);
        result.Items.Should().BeEmpty();
        await _pok.DidNotReceiveWithAnyArgs().ListActivePlansAsync(default!, default);
    }

    [Fact]
    public async Task POK_list_unreadable_fails_rather_than_guessing_and_writes_nothing()
    {
        _pok.ListActivePlansAsync(Merchant, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK is unavailable."));

        Func<Task> act = () => Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        _db.PokSubscriptionPlans.Should().BeEmpty();
    }

    [Fact]
    public async Task Reads_only_never_creates_rotates_or_stores_anything()
    {
        _onPok.Add(OnPok(PokPlanCatalog.All[0], "pokplan-reuse-12345"));

        await Sut().Handle(new GetPokProvisionPreviewQuery(), default);

        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        await _pok.DidNotReceiveWithAnyArgs().RotatePlanWebhookSecretAsync(default!, default!, default);
        await _pok.DidNotReceiveWithAnyArgs().SetDunningPolicyAsync(default!, default!, default!, default!, default);
        _db.PokSubscriptionPlans.Should().BeEmpty();
    }

    [Fact]
    public async Task No_merchant_configured_is_refused()
    {
        GetPokProvisionPreviewHandler sut = new(_db, _pok, PokTestSettings.Pok(null));

        Func<Task> act = () => sut.Handle(new GetPokProvisionPreviewQuery(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }
}
