using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/platform/pok/plans/provision (AdminOnly, W1 S2): creates whichever of the 12 catalogue plans
/// (<see cref="PokPlanCatalog"/>) the active POK merchant doesn't have yet. Safe to re-run: a plan with an active row
/// for (merchant, tier, interval, currency, founding) is skipped. Active rows that match no catalogue plan (W2: the
/// founding plans created earlier) are reported as "retired_kept" and left exactly as they are. Works on whatever merchant this environment points
/// at, whatever <c>Billing:Provider</c> says, so the plans can exist before the switch flips.
/// <para>Order matters, and each step is there for a reason found in the staging probe (pok-gate evidence S-P2..S-P7):</para>
/// <list type="number">
/// <item>The dunning policy is set to retries on days 1, 3 and 7, then <c>unpaid</c>, and read back; any difference
/// stops the run before a single plan exists. POK's default is [2,4] then <c>canceled</c>: one missed charge would
/// cancel a studio four days later.</item>
/// <item>A plan's <c>webhookSecret</c> is returned only on create, so it goes to the secrets store straight away
/// (3 tries); if that keeps failing, the secret is rotated once and saved again; if that fails too, the run stops
/// and the row is NOT written (a plan without its secret can't verify a single webhook).</item>
/// <item>Nothing is ever archived: archiving a plan with no subscribers deletes it on POK.</item>
/// </list>
/// </summary>
public record ProvisionPokPlansCommand : IRequest<PokProvisionResultResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.PokPlansProvisioned;
    public string AuditTargetType => AuditTargetTypes.Platform;
    public Guid AuditTargetId => Guid.Empty;
}

public class ProvisionPokPlansValidator : AbstractValidator<ProvisionPokPlansCommand>
{
    // No input: the merchant and URLs come from configuration, the plans from PokPlanCatalog.
}

public class ProvisionPokPlansHandler(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    ISecretsProvider secrets,
    TimeProvider clock,
    ILogger<ProvisionPokPlansHandler> logger)
    : IRequestHandler<ProvisionPokPlansCommand, PokProvisionResultResponse>
{
    public const string DunningPolicyName = "TattooOS default";
    public static readonly IReadOnlyList<int> DunningRetryDays = [1, 3, 7];
    public const string DunningTerminalState = "unpaid";

    /// <summary>Outcome for a stored row that is no longer in the catalogue (W2: founding). Left as it is.</summary>
    public const string RetiredKeptOutcome = "retired_kept";

    /// <summary>Backoff between secret-store attempts (3 attempts = 2 waits).</summary>
    internal static readonly TimeSpan[] SecretRetryDelays = [TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(600)];

    public async Task<PokProvisionResultResponse> Handle(ProvisionPokPlansCommand command, CancellationToken ct)
    {
        string merchant = settings.ActiveMerchantId
            ?? throw new BusinessRuleViolationException(
                "POK subscriptions aren't set up in this environment: no active POK merchant is configured.");
        RequireHttps(settings.WebhookUrl, "webhook");
        RequireHttps(settings.RedirectUrl, "return");
        RequireHttps(settings.FailRedirectUrl, "failed-payment return");
        string merchantPrefix = PokIds.Prefix(merchant);

        // 1. Dunning first, read back and compared.
        await pok.SetDunningPolicyAsync(merchant, DunningPolicyName, DunningRetryDays, DunningTerminalState, ct);
        PokDunningPolicy readBack = await pok.GetDunningPolicyAsync(merchant, ct);
        string? mismatch = DunningMismatch(readBack);
        PokDunningResultResponse dunning = new(mismatch is null, readBack.RetryIntervalsDays, readBack.TerminalState, mismatch);
        if (mismatch is not null)
        {
            logger.LogError("POK plan provisioning stopped for merchant {MerchantPrefix}: dunning policy read back wrong", merchantPrefix);
            List<PokProvisionItemResponse> untouched = PokPlanCatalog.All.Select(d => Item(d, "not_attempted", null, null)).ToList();
            return new PokProvisionResultResponse(merchantPrefix, dunning, untouched, 0, 0, 0, Stopped: true);
        }

        // 2. Each missing plan: create, secret to the store, then the row.
        List<PokSubscriptionPlan> existing = await db.PokSubscriptionPlans
            .Where(p => p.PokMerchantId == merchant && p.IsActive)
            .ToListAsync(ct);

        List<PokProvisionItemResponse> items = [];
        bool stopped = false;
        foreach (PokPlanDefinition definition in PokPlanCatalog.All)
        {
            if (stopped)
            {
                items.Add(Item(definition, "not_attempted", null, null));
                continue;
            }

            PokSubscriptionPlan? row = existing.FirstOrDefault(p => Matches(p, definition));
            if (row is not null)
            {
                items.Add(Item(definition, "already_there", PokIds.Prefix(row.PokPlanId), null));
                continue;
            }

            (PokProvisionItemResponse item, bool ok) = await ProvisionOneAsync(merchant, definition, ct);
            items.Add(item);
            stopped = !ok;
        }

        // Rows no longer in the catalogue (founding, W2): reported, never touched, never archived.
        List<PokProvisionItemResponse> retired = existing
            .Where(p => !PokPlanCatalog.All.Any(d => Matches(p, d)))
            .OrderBy(p => p.CreatedAt)
            .Select(p => new PokProvisionItemResponse(
                PokPlanCatalog.RetiredName(p.PlanId, p.BillingInterval, p.IsFounding, p.TotalCycles, p.IsLaunchOffer), p.Currency,
                p.BillingInterval.ToString(), p.IsFounding, RetiredKeptOutcome, PokIds.Prefix(p.PokPlanId), null, p.IsLaunchOffer))
            .ToList();
        items.AddRange(retired);

        int created = items.Count(i => i.Outcome == "created");
        int already = items.Count(i => i.Outcome == "already_there");
        int failed = items.Count(i => i.Outcome == "failed");
        logger.LogInformation(
            "POK plan provisioning for merchant {MerchantPrefix}: {Created} created, {AlreadyThere} already there, {Failed} failed, {RetiredKept} retired kept",
            merchantPrefix, created, already, failed, retired.Count);
        return new PokProvisionResultResponse(merchantPrefix, dunning, items, created, already, failed, stopped);
    }

    private async Task<(PokProvisionItemResponse Item, bool Ok)> ProvisionOneAsync(
        string merchant, PokPlanDefinition definition, CancellationToken ct)
    {
        PokCreatedPlan created;
        try
        {
            created = await pok.CreatePlanAsync(merchant, new PokPlanSpec(
                definition.Name, null, definition.Amount, definition.Currency, definition.Frequency, definition.TotalCycles,
                settings.WebhookUrl, settings.RedirectUrl, settings.FailRedirectUrl), ct);
        }
        catch (ServiceUnavailableException ex)
        {
            // Includes PokSubscriptionRequestRejectedException (POK refused); no plan exists, so nothing to clean up.
            logger.LogError("POK plan provisioning: creating {PlanName} {Currency} failed ({ErrorType})",
                definition.Name, definition.Currency, ex.GetType().Name);
            return (Item(definition, "failed", null, "POK refused or was unavailable when creating this plan."), false);
        }

        string pokPrefix = PokIds.Prefix(created.PokPlanId);
        string secretPath = $"{settings.SecretsPathPrefix}/{merchant}/plans/{created.PokPlanId}";

        bool saved = await SaveSecretAsync(secretPath, created.WebhookSecret, ct);
        if (!saved)
        {
            // Recovery: a new secret, saved again. The plan already exists on POK, so this is the only way to get a
            // secret for it (a GET never returns one).
            try
            {
                string rotated = await pok.RotatePlanWebhookSecretAsync(merchant, created.PokPlanId, ct);
                saved = await SaveSecretAsync(secretPath, rotated, ct);
            }
            catch (ServiceUnavailableException ex)
            {
                logger.LogError("POK plan provisioning: rotating the secret of plan {PokPlanPrefix} failed ({ErrorType})",
                    pokPrefix, ex.GetType().Name);
            }
        }

        if (!saved)
        {
            logger.LogError(
                "POK plan provisioning stopped: plan {PokPlanPrefix} exists on POK but its webhook secret could not be stored",
                pokPrefix);
            return (Item(definition, "failed", pokPrefix,
                "The plan was created on POK, but its webhook secret couldn't be stored, so it wasn't recorded here. "
                + "Fix the secrets store and run Provision again: it creates a fresh plan. The unrecorded one has no "
                + "subscribers and can be deleted in the POK dashboard."), false);
        }

        db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
        {
            PlanId = definition.PlanId,
            BillingInterval = definition.Interval,
            Currency = definition.Currency,
            Amount = definition.Amount,
            TotalCycles = definition.TotalCycles,
            IsFounding = definition.IsFounding,
            IsLaunchOffer = definition.IsLaunchOffer,
            PokMerchantId = merchant,
            PokPlanId = created.PokPlanId,
            WebhookSecretPath = secretPath,
            IsActive = true,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        });
        // One save per plan: a later failure keeps every plan already recorded, so a re-run skips them.
        await db.SaveChangesAsync(ct);
        return (Item(definition, "created", pokPrefix, null), true);
    }

    private async Task<bool> SaveSecretAsync(string path, string secret, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                await secrets.SetSecretAsync(path, new Dictionary<string, string> { ["webhookSecret"] = secret }, ct);
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("POK plan provisioning: storing a plan webhook secret failed (attempt {Attempt}, {ErrorType})",
                    attempt + 1, ex.GetType().Name);
                if (attempt >= SecretRetryDelays.Length)
                    return false;
                await Task.Delay(SecretRetryDelays[attempt], clock, ct);
            }
        }
    }

    internal static string? DunningMismatch(PokDunningPolicy policy)
    {
        List<string> problems = [];
        if (!policy.RetryIntervalsDays.SequenceEqual(DunningRetryDays))
            problems.Add($"retry days are [{string.Join(",", policy.RetryIntervalsDays)}], expected [{string.Join(",", DunningRetryDays)}]");
        if (!string.Equals(policy.TerminalState, DunningTerminalState, StringComparison.OrdinalIgnoreCase))
            problems.Add($"final state is '{policy.TerminalState}', expected '{DunningTerminalState}'");
        return problems.Count == 0 ? null : string.Join("; ", problems);
    }

    // IsLaunchOffer is compared (W1 S5a): the offer definitions share every other field with a standard row, so without
    // it a merchant's 12 standard rows would "match" them and the offer plans would never be created. Amount is not
    // compared: a POK plan's price is frozen, so a row is matched by its shape, not by what it charges.
    internal static bool Matches(PokSubscriptionPlan row, PokPlanDefinition definition) =>
        row.PlanId == definition.PlanId
        && row.BillingInterval == definition.Interval
        && row.IsFounding == definition.IsFounding
        && row.IsLaunchOffer == definition.IsLaunchOffer
        && string.Equals(row.Currency, definition.Currency, StringComparison.OrdinalIgnoreCase);

    private static PokProvisionItemResponse Item(PokPlanDefinition d, string outcome, string? pokPrefix, string? error) =>
        new(d.Name, d.Currency, d.Interval.ToString(), d.IsFounding, outcome, pokPrefix, error, d.IsLaunchOffer);

    private static void RequireHttps(string url, string which)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) || uri.Scheme != Uri.UriSchemeHttps || uri.IsLoopback)
            throw new BusinessRuleViolationException(
                $"POK subscriptions aren't set up in this environment: the {which} URL isn't a public https address.");
    }
}
