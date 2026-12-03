using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S2 Phase 2. Dunning first (read back, stop on a difference), secret stored before the row, never archive.
public class ProvisionPokPlansHandlerTests
{
    private const string Merchant = "merchant-test";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IBillingProviderSettings _settings = PokTestSettings.Pok(Merchant);
    private int _planCounter;

    public ProvisionPokPlansHandlerTests()
    {
        _pok.GetDunningPolicyAsync(Merchant, Arg.Any<CancellationToken>())
            .Returns(new PokDunningPolicy("TattooOS default", [1, 3, 7], "unpaid", true));
        _pok.CreatePlanAsync(Merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PokCreatedPlan($"pokplan-{++_planCounter:D4}-abcdef", $"secret-{_planCounter}"));
    }

    private ProvisionPokPlansHandler Sut() =>
        new(_db, _pok, _settings, _secrets, new FixedTimeProvider(Now), NullLogger<ProvisionPokPlansHandler>.Instance);

    [Fact]
    public async Task A_first_run_sets_dunning_then_creates_all_15_plans_with_their_secrets_stored()
    {
        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeFalse();
        result.Created.Should().Be(15);
        result.Dunning.Ok.Should().BeTrue();
        result.MerchantPrefix.Should().Be("merchant…");
        // Dunning is set and read back before the first plan is created.
        _pok.ReceivedCalls().Select(c => c.GetMethodInfo().Name).Take(3).Should().Equal(
            nameof(IPokSubscriptionClient.SetDunningPolicyAsync), nameof(IPokSubscriptionClient.GetDunningPolicyAsync),
            nameof(IPokSubscriptionClient.CreatePlanAsync));
        await _pok.Received(1).SetDunningPolicyAsync(Merchant, "TattooOS default",
            Arg.Is<IReadOnlyList<int>>(d => d.SequenceEqual(new[] { 1, 3, 7 })), "unpaid", Arg.Any<CancellationToken>());

        List<PokSubscriptionPlan> rows = await _db.PokSubscriptionPlans.ToListAsync();
        rows.Should().HaveCount(15);
        rows.Should().OnlyContain(r => r.IsActive && r.PokMerchantId == Merchant
            && r.WebhookSecretPath == $"platform/pok-merchants/{Merchant}/plans/{r.PokPlanId}");
        await _secrets.Received(15).SetSecretAsync(
            Arg.Is<string>(p => p.StartsWith($"platform/pok-merchants/{Merchant}/plans/")),
            Arg.Is<Dictionary<string, string>>(d => d.ContainsKey("webhookSecret")), Arg.Any<CancellationToken>());
        await _pok.DidNotReceiveWithAnyArgs().ArchivePlanAsync(default!, default!, default);

        // The plan spec carries the URLs and the founding cycle count.
        await _pok.Received(3).CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s => s.TotalCycles == 12 && s.Currency == "ALL"), Arg.Any<CancellationToken>());
        await _pok.Received(15).CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s =>
            s.WebhookUrl == PokTestSettings.WebhookUrl && s.RedirectUrl == PokTestSettings.RedirectUrl && s.FailRedirectUrl == PokTestSettings.FailRedirectUrl),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_dunning_policy_that_reads_back_wrong_stops_before_any_plan_exists()
    {
        _pok.GetDunningPolicyAsync(Merchant, Arg.Any<CancellationToken>())
            .Returns(new PokDunningPolicy("Default", [2, 4], "canceled", true));

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeTrue();
        result.Dunning.Ok.Should().BeFalse();
        result.Dunning.Mismatch.Should().Contain("[2,4]").And.Contain("canceled");
        result.Items.Should().OnlyContain(i => i.Outcome == "not_attempted");
        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_re_run_skips_plans_that_already_have_a_row()
    {
        await Sut().Handle(new ProvisionPokPlansCommand(), default);
        _pok.ClearReceivedCalls();

        PokProvisionResultResponse again = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        again.Created.Should().Be(0);
        again.AlreadyThere.Should().Be(15);
        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.CountAsync()).Should().Be(15);
    }

    [Fact]
    public async Task A_secrets_store_that_keeps_failing_rotates_once_then_stops_without_writing_the_row()
    {
        _secrets.SetSecretAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("vault down"));
        _pok.RotatePlanWebhookSecretAsync(Merchant, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("rotated-secret");

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeTrue();
        result.Failed.Should().Be(1);
        result.Items[0].Outcome.Should().Be("failed");
        result.Items[0].PokPlanIdPrefix.Should().Be("pokplan-…");
        result.Items.Skip(1).Should().OnlyContain(i => i.Outcome == "not_attempted");
        await _pok.Received(1).CreatePlanAsync(Merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>());
        await _pok.Received(1).RotatePlanWebhookSecretAsync(Merchant, "pokplan-0001-abcdef", Arg.Any<CancellationToken>());
        await _secrets.Received(6).SetSecretAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>());
        (await _db.PokSubscriptionPlans.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_secret_saved_after_rotation_records_the_plan_and_carries_on()
    {
        int calls = 0;
        _secrets.SetSecretAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++calls <= 3 ? Task.FromException(new HttpRequestException("vault blip")) : Task.CompletedTask);
        _pok.RotatePlanWebhookSecretAsync(Merchant, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("rotated-secret");

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Created.Should().Be(15);
        await _secrets.Received(1).SetSecretAsync(Arg.Any<string>(),
            Arg.Is<Dictionary<string, string>>(d => d["webhookSecret"] == "rotated-secret"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task POK_refusing_a_plan_stops_the_run_and_keeps_what_was_recorded()
    {
        int creates = 0;
        _pok.CreatePlanAsync(Merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>())
            .Returns(_ => ++creates == 3
                ? Task.FromException<PokCreatedPlan>(new PokSubscriptionRequestRejectedException(400, null))
                : Task.FromResult(new PokCreatedPlan($"pokplan-{creates:D4}-abcdef", "s")));

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Created.Should().Be(2);
        result.Failed.Should().Be(1);
        result.Stopped.Should().BeTrue();
        (await _db.PokSubscriptionPlans.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task Without_an_active_merchant_nothing_is_called()
    {
        IBillingProviderSettings none = PokTestSettings.Pok(merchant: null);
        ProvisionPokPlansHandler sut = new(_db, _pok, none, _secrets, new FixedTimeProvider(Now), NullLogger<ProvisionPokPlansHandler>.Instance);

        Func<Task> act = () => sut.Handle(new ProvisionPokPlansCommand(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        await _pok.DidNotReceiveWithAnyArgs().SetDunningPolicyAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public void Provisioning_is_audited_as_a_platform_action()
    {
        ProvisionPokPlansCommand command = new();
        command.AuditAction.Should().Be("Platform.PokPlansProvisioned");
        command.AuditTargetId.Should().Be(Guid.Empty);
    }
}

/// <summary>An <see cref="IBillingProviderSettings"/> for POK tests (W1 S2).</summary>
internal static class PokTestSettings
{
    public const string WebhookUrl = "https://app.example.test/api/v1/webhooks/pok/subscriptions";
    public const string RedirectUrl = "https://app.example.test/billing/pok-return";
    public const string FailRedirectUrl = "https://app.example.test/billing/pok-return?failed=1";

    public static IBillingProviderSettings Pok(string? merchant, BillingProvider provider = BillingProvider.Pok)
    {
        IBillingProviderSettings settings = Substitute.For<IBillingProviderSettings>();
        settings.Provider.Returns(provider);
        settings.ActiveMerchantId.Returns(merchant);
        settings.SecretsPathPrefix.Returns("platform/pok-merchants");
        settings.WebhookUrl.Returns(WebhookUrl);
        settings.RedirectUrl.Returns(RedirectUrl);
        settings.FailRedirectUrl.Returns(FailRedirectUrl);
        return settings;
    }
}
