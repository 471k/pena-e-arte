using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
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
    private readonly List<PokPlanInfo> _onPok = []; // DUP1: the fake POK's plan list
    private int _planCounter;

    public ProvisionPokPlansHandlerTests()
    {
        _pok.GetDunningPolicyAsync(Merchant, Arg.Any<CancellationToken>())
            .Returns(new PokDunningPolicy("TattooOS default", [1, 3, 7], "unpaid", true));
        _pok.CreatePlanAsync(Merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>())
            .Returns(_ => new PokCreatedPlan($"pokplan-{++_planCounter:D4}-abcdef", $"secret-{_planCounter}"));
        _pok.ListActivePlansAsync(Merchant, Arg.Any<CancellationToken>())
            .Returns(_ => (IReadOnlyList<PokPlanInfo>)_onPok.ToList());
    }

    private ProvisionPokPlansHandler Sut(ILogger<ProvisionPokPlansHandler>? logger = null) =>
        new(_db, _pok, _settings, _secrets, new FixedTimeProvider(Now), logger ?? NullLogger<ProvisionPokPlansHandler>.Instance);

    [Fact]
    public async Task A_first_run_sets_dunning_then_creates_all_24_plans_with_their_secrets_stored()
    {
        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeFalse();
        result.Created.Should().Be(24); // 12 standard + 12 launch offer (W1 S5a)
        result.Dunning.Ok.Should().BeTrue();
        result.MerchantPrefix.Should().Be("merchant…");
        // Dunning is set and read back before the first plan is created; DUP1: POK's plans are listed in between, once.
        _pok.ReceivedCalls().Select(c => c.GetMethodInfo().Name).Take(4).Should().Equal(
            nameof(IPokSubscriptionClient.SetDunningPolicyAsync), nameof(IPokSubscriptionClient.GetDunningPolicyAsync),
            nameof(IPokSubscriptionClient.ListActivePlansAsync), nameof(IPokSubscriptionClient.CreatePlanAsync));
        await _pok.Received(1).ListActivePlansAsync(Merchant, Arg.Any<CancellationToken>());
        await _pok.Received(1).SetDunningPolicyAsync(Merchant, "TattooOS default",
            Arg.Is<IReadOnlyList<int>>(d => d.SequenceEqual(new[] { 1, 3, 7 })), "unpaid", Arg.Any<CancellationToken>());

        List<PokSubscriptionPlan> rows = await _db.PokSubscriptionPlans.ToListAsync();
        rows.Should().HaveCount(24);
        rows.Should().NotContain(r => r.IsFounding); // W2: no new founding plans
        rows.Count(r => r.IsLaunchOffer).Should().Be(12);
        rows.Single(r => r.IsLaunchOffer && r.PlanId == PokPlanCatalog.SoloPlanId && r.Currency == "ALL"
            && r.BillingInterval == BillingInterval.Monthly).Amount.Should().Be(400m);
        await _pok.Received(1).CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s =>
            s.Name == "TattooOS Solo (monthly, launch offer)" && s.Amount == 400m && s.Currency == "ALL"), Arg.Any<CancellationToken>());
        rows.Should().OnlyContain(r => r.IsActive && r.PokMerchantId == Merchant
            && r.WebhookSecretPath == $"platform/pok-merchants/{Merchant}/plans/{r.PokPlanId}");
        await _secrets.Received(24).SetSecretAsync(
            Arg.Is<string>(p => p.StartsWith($"platform/pok-merchants/{Merchant}/plans/")),
            Arg.Is<Dictionary<string, string>>(d => d.ContainsKey("webhookSecret")), Arg.Any<CancellationToken>());
        await _pok.DidNotReceiveWithAnyArgs().ArchivePlanAsync(default!, default!, default);

        // The plan spec carries the URLs, and no plan has a charge limit (W2: no founding plan).
        await _pok.DidNotReceive().CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s => s.TotalCycles != null), Arg.Any<CancellationToken>());
        await _pok.Received(24).CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s =>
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
        again.AlreadyThere.Should().Be(24);
        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        // Nothing missing, so POK's plans aren't even listed.
        await _pok.DidNotReceiveWithAnyArgs().ListActivePlansAsync(default!, default);
        (await _db.PokSubscriptionPlans.CountAsync()).Should().Be(24);
    }

    // W2: a merchant provisioned with the old 15 (12 + 3 founding) gets no new standard plan, and the founding rows are
    // reported as retired and left exactly as they were: active, same POK ids, nothing archived. W1 S5a: it gets only the
    // 12 launch-offer plans (Matches compares IsLaunchOffer, so the standard rows don't "match" them). Production's
    // merchant is in this state today.
    [Fact]
    public async Task A_merchant_holding_the_old_15_gets_only_the_12_offer_plans_and_keeps_the_3_founding_rows()
    {
        foreach (PokPlanDefinition d in PokPlanCatalog.All.Where(d => !d.IsLaunchOffer))
            _db.PokSubscriptionPlans.Add(Row(d.PlanId, d.Interval, d.Currency, d.Amount, isFounding: false));
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 1500m, isFounding: true));
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "ALL", 3400m, isFounding: true));
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.StudioPlusPlanId, BillingInterval.Monthly, "ALL", 6800m, isFounding: true));
        await _db.SaveChangesAsync();

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeFalse();
        result.Created.Should().Be(12);
        result.AlreadyThere.Should().Be(12);
        result.Failed.Should().Be(0);
        result.Items.Where(i => i.Outcome == "created").Should().OnlyContain(i => i.IsLaunchOffer);
        result.Items.Where(i => i.Outcome == "already_there").Should().OnlyContain(i => !i.IsLaunchOffer);
        List<PokProvisionItemResponse> retired = result.Items.Where(i => i.Outcome == "retired_kept").ToList();
        retired.Should().HaveCount(3);
        retired.Should().OnlyContain(i => i.IsFounding && i.Currency == "ALL" && i.Name.Contains("founding"));
        await _pok.Received(12).CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s => s.Name.EndsWith(", launch offer)")), Arg.Any<CancellationToken>());
        await _pok.DidNotReceive().CreatePlanAsync(Merchant, Arg.Is<PokPlanSpec>(s => !s.Name.EndsWith(", launch offer)")), Arg.Any<CancellationToken>());
        await _pok.DidNotReceiveWithAnyArgs().ArchivePlanAsync(default!, default!, default);
        List<PokSubscriptionPlan> founding = await _db.PokSubscriptionPlans.Where(p => p.IsFounding).ToListAsync();
        founding.Should().HaveCount(3).And.OnlyContain(p => p.IsActive && p.ArchivedAt == null && p.TotalCycles == 12);
        (await _db.PokSubscriptionPlans.CountAsync()).Should().Be(27);
        (await _db.PokSubscriptionPlans.CountAsync(p => p.IsLaunchOffer)).Should().Be(12);
    }

    private static PokSubscriptionPlan Row(Guid planId, BillingInterval interval, string currency, decimal amount, bool isFounding) => new()
    {
        PlanId = planId,
        BillingInterval = interval,
        Currency = currency,
        Amount = amount,
        IsFounding = isFounding,
        TotalCycles = isFounding ? PokPlanCatalog.FoundingCycles : null,
        PokMerchantId = Merchant,
        PokPlanId = $"old-{Guid.NewGuid():N}",
        WebhookSecretPath = "platform/pok-merchants/test",
        IsActive = true,
    };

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

        result.Created.Should().Be(24); // the whole catalogue, 12 standard + 12 launch offer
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

    // ── DUP1 (9 Dec 2026): ask POK first, reuse a plan it already has ─────────────────────────────────────────────────

    private static PokPlanDefinition SoloAllMonthly =>
        PokPlanCatalog.All.Single(d => d.PlanId == PokPlanCatalog.SoloPlanId && d.Currency == "ALL"
            && d.Interval == BillingInterval.Monthly && !d.IsLaunchOffer);

    /// <summary>A plan on the fake POK exactly as provisioning would have created it for <paramref name="d"/>.</summary>
    private static PokPlanInfo OnPok(PokPlanDefinition d, string id, DateTime? createdAt = null) =>
        new(id, d.Name, d.Amount, d.Currency, d.Frequency, d.TotalCycles, IsActive: true, HasSubscriptions: false,
            PokTestSettings.WebhookUrl, createdAt ?? new DateTime(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc));

    [Fact]
    public async Task A_plan_POK_already_has_is_reused_not_created_and_recorded_like_a_created_one()
    {
        _onPok.Add(OnPok(SoloAllMonthly, "pokdup01-existing"));
        _pok.RotatePlanWebhookSecretAsync(Merchant, "pokdup01-existing", Arg.Any<CancellationToken>()).Returns("rotated-secret");

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeFalse();
        result.Created.Should().Be(23);
        result.AlreadyThere.Should().Be(1);
        PokProvisionItemResponse item = result.Items.Single(i => i.Outcome == "already_there");
        item.Name.Should().Be("TattooOS Solo (monthly)");
        item.Currency.Should().Be("ALL");
        item.PokPlanIdPrefix.Should().Be("pokdup01…");
        // No create call for that plan: the fake POK keeps one plan of that shape, not two.
        await _pok.DidNotReceive().CreatePlanAsync(Merchant,
            Arg.Is<PokPlanSpec>(s => s.Name == SoloAllMonthly.Name && s.Currency == "ALL"), Arg.Any<CancellationToken>());
        await _pok.Received(23).CreatePlanAsync(Merchant, Arg.Any<PokPlanSpec>(), Arg.Any<CancellationToken>());
        // Its id is stored as a created plan's is: a new webhook secret (a GET never returns one) in the store, then the row.
        await _pok.Received(1).RotatePlanWebhookSecretAsync(Merchant, "pokdup01-existing", Arg.Any<CancellationToken>());
        await _secrets.Received(1).SetSecretAsync($"platform/pok-merchants/{Merchant}/plans/pokdup01-existing",
            Arg.Is<Dictionary<string, string>>(d => d["webhookSecret"] == "rotated-secret"), Arg.Any<CancellationToken>());
        PokSubscriptionPlan row = await _db.PokSubscriptionPlans.SingleAsync(p => p.PokPlanId == "pokdup01-existing");
        row.Should().BeEquivalentTo(new
        {
            PlanId = PokPlanCatalog.SoloPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "ALL",
            Amount = 2000m,
            IsLaunchOffer = false,
            IsFounding = false,
            PokMerchantId = Merchant,
            IsActive = true,
            WebhookSecretPath = $"platform/pok-merchants/{Merchant}/plans/pokdup01-existing",
        });
        (await _db.PokSubscriptionPlans.CountAsync()).Should().Be(24);
        await _pok.DidNotReceiveWithAnyArgs().ArchivePlanAsync(default!, default!, default);
    }

    [Fact]
    public async Task With_no_matching_plan_on_POK_each_missing_plan_is_created_once()
    {
        // Plans that share a name but not the terms: the ALL price in EUR (the EUR twin costs 22), another price,
        // another environment's webhook, a name one space longer.
        _onPok.Add(OnPok(SoloAllMonthly, "pokeur01-other") with { Currency = "EUR" });
        _onPok.Add(OnPok(SoloAllMonthly, "pokprice-other") with { Amount = 1999m });
        _onPok.Add(OnPok(SoloAllMonthly, "pokhook1-other") with { WebhookUrl = "https://other-env.example.test/hook" });
        _onPok.Add(OnPok(SoloAllMonthly, "pokname1-other") with { Name = "TattooOS Solo (monthly) " });

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Created.Should().Be(24);
        await _pok.Received(1).CreatePlanAsync(Merchant,
            Arg.Is<PokPlanSpec>(s => s.Name == SoloAllMonthly.Name && s.Currency == "ALL"), Arg.Any<CancellationToken>());
        await _pok.DidNotReceiveWithAnyArgs().RotatePlanWebhookSecretAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.AnyAsync(p => p.PokPlanId.EndsWith("-other"))).Should().BeFalse();
    }

    [Fact]
    public async Task Several_matching_plans_on_POK_reuse_the_oldest_and_warn_with_the_count()
    {
        DateTime day = new(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc);
        _onPok.Add(OnPok(SoloAllMonthly, "pokdup03-newest", day.AddHours(3)));
        _onPok.Add(OnPok(SoloAllMonthly, "pokdup01-oldest", day.AddHours(1)));
        _onPok.Add(OnPok(SoloAllMonthly, "pokdup02-middle", day.AddHours(2)));
        _pok.RotatePlanWebhookSecretAsync(Merchant, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("rotated-secret");
        ListLogger<ProvisionPokPlansHandler> logger = new();

        PokProvisionResultResponse result = await Sut(logger).Handle(new ProvisionPokPlansCommand(), default);

        result.AlreadyThere.Should().Be(1);
        (await _db.PokSubscriptionPlans.SingleAsync(p => p.PlanId == PokPlanCatalog.SoloPlanId && p.Currency == "ALL"
            && p.BillingInterval == BillingInterval.Monthly && !p.IsLaunchOffer)).PokPlanId.Should().Be("pokdup01-oldest");
        await _pok.Received(1).RotatePlanWebhookSecretAsync(Merchant, "pokdup01-oldest", Arg.Any<CancellationToken>());
        await _pok.DidNotReceive().RotatePlanWebhookSecretAsync(Merchant, Arg.Is<string>(id => id != "pokdup01-oldest"), Arg.Any<CancellationToken>());
        string warning = logger.Messages(LogLevel.Warning).Should().ContainSingle().Subject;
        warning.Should().Contain("3 active POK plans match TattooOS Solo (monthly) ALL").And.Contain("pokdup01…");
        // Ids appear by their 8-character prefix only.
        logger.Entries.Should().NotContain(e => e.Message.Contains("pokdup01-oldest") || e.Message.Contains("pokdup02") || e.Message.Contains("pokdup03"));
    }

    [Fact]
    public void The_oldest_pick_is_the_same_on_every_run()
    {
        DateTime at = new(2026, 12, 8, 9, 0, 0, DateTimeKind.Utc);
        List<PokPlanInfo> plans =
        [
            OnPok(SoloAllMonthly, "pok-b", at),
            OnPok(SoloAllMonthly, "pok-0", at) with { CreatedAt = null },
            OnPok(SoloAllMonthly, "pok-a", at),
        ];
        HashSet<string> none = [];

        (PokPlanInfo? first, int count) = ProvisionPokPlansHandler.FindReusable(plans, SoloAllMonthly, PokTestSettings.WebhookUrl, none);
        plans.Reverse();
        (PokPlanInfo? second, _) = ProvisionPokPlansHandler.FindReusable(plans, SoloAllMonthly, PokTestSettings.WebhookUrl, none);

        count.Should().Be(3);
        first!.Id.Should().Be("pok-a"); // same time: the lowest id; no time ("pok-0"): last, whatever its id
        second!.Id.Should().Be("pok-a");
    }

    [Fact]
    public async Task A_POK_plan_a_row_already_records_is_not_reused_and_an_archived_one_is_ignored()
    {
        // An old, inactive row of ours holds this POK plan (its id is unique in the table).
        _db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
        {
            PlanId = PokPlanCatalog.SoloPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "ALL",
            Amount = 2000m,
            PokMerchantId = Merchant,
            PokPlanId = "pokheld1-recorded",
            WebhookSecretPath = "platform/pok-merchants/x",
            IsActive = false,
        });
        await _db.SaveChangesAsync();
        _onPok.Add(OnPok(SoloAllMonthly, "pokheld1-recorded"));
        _onPok.Add(OnPok(SoloAllMonthly, "pokarch1-archived") with { IsActive = false });

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Created.Should().Be(24);
        await _pok.DidNotReceiveWithAnyArgs().RotatePlanWebhookSecretAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.CountAsync(p => p.PokPlanId == "pokheld1-recorded")).Should().Be(1);
    }

    [Fact]
    public async Task When_POKs_plans_cannot_be_listed_nothing_is_created()
    {
        _pok.ListActivePlansAsync(Merchant, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK request failed (503)."));

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeTrue();
        result.Failed.Should().Be(1);
        result.Items[0].Outcome.Should().Be("failed");
        result.Items[0].Error.Should().Contain("Couldn't read the plans already on POK");
        result.Items.Skip(1).Where(i => i.Outcome != "retired_kept").Should().OnlyContain(i => i.Outcome == "not_attempted");
        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_reused_plan_whose_new_secret_cannot_be_stored_stops_without_a_row()
    {
        _onPok.Add(OnPok(PokPlanCatalog.All[0], "pokdup01-existing"));
        _pok.RotatePlanWebhookSecretAsync(Merchant, "pokdup01-existing", Arg.Any<CancellationToken>()).Returns("rotated-secret");
        _secrets.SetSecretAsync(Arg.Any<string>(), Arg.Any<Dictionary<string, string>>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("vault down"));

        PokProvisionResultResponse result = await Sut().Handle(new ProvisionPokPlansCommand(), default);

        result.Stopped.Should().BeTrue();
        result.Items[0].Outcome.Should().Be("failed");
        result.Items[0].PokPlanIdPrefix.Should().Be("pokdup01…");
        result.Items[0].Error.Should().Contain("already exists on POK");
        await _pok.DidNotReceiveWithAnyArgs().CreatePlanAsync(default!, default!, default);
        (await _db.PokSubscriptionPlans.AnyAsync()).Should().BeFalse();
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
