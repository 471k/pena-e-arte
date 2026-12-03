using System.Globalization;
using System.Text;
using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokWebhookReceipt
{
    /// <summary>Verified and stored for processing.</summary>
    Stored,

    /// <summary>Verified, and this event id was already stored: a retry or a manual resend.</summary>
    Duplicate,

    /// <summary>Not verifiable: unknown plan, bad or stale signature, or a body that isn't a POK event.</summary>
    Rejected
}

/// <summary>
/// A POST from POK to the subscriptions webhook (W1). The endpoint is anonymous (POK has no JWT), so nothing in
/// the body is trusted until the signature checks out against the secret of the plan the event names. The body
/// is read once, only to find that plan; an unknown plan id is rejected like a bad signature. A verified event
/// is stored (deduplicated by POK's event id) and processed after the response, since POK expects a 2xx within
/// 10 seconds.
/// </summary>
public record ReceivePokSubscriptionWebhookCommand(byte[] RawBody, string? SignatureHeader) : IRequest<PokWebhookReceipt>;

public class ReceivePokSubscriptionWebhookValidator : AbstractValidator<ReceivePokSubscriptionWebhookCommand>
{
    /// <summary>POK's subscription events are well under a kilobyte; anything this large is not one.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    public ReceivePokSubscriptionWebhookValidator()
    {
        RuleFor(c => c.RawBody).NotNull().Must(b => b.Length is > 0 and <= MaxBodyBytes)
            .WithMessage("The webhook body is empty or too large.");
        RuleFor(c => c.SignatureHeader).NotEmpty().MaximumLength(1024);
    }
}

public class ReceivePokSubscriptionWebhookHandler(
    IAppDbContext db,
    ISecretsProvider secrets,
    TimeProvider clock,
    IJobScheduler jobs,
    ILogger<ReceivePokSubscriptionWebhookHandler> logger)
    : IRequestHandler<ReceivePokSubscriptionWebhookCommand, PokWebhookReceipt>
{
    public async Task<PokWebhookReceipt> Handle(ReceivePokSubscriptionWebhookCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (!TryReadEnvelope(command.RawBody, now, out Envelope envelope))
        {
            logger.LogWarning("POK subscription webhook refused: not a POK subscription event");
            return PokWebhookReceipt.Rejected;
        }

        PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.PokPlanId == envelope.PlanId, ct);
        if (plan is null)
        {
            logger.LogWarning("POK subscription webhook refused: event names an unknown plan");
            return PokWebhookReceipt.Rejected;
        }

        string secret;
        try
        {
            secret = await secrets.GetSecretAsync($"{plan.WebhookSecretPath}:webhookSecret", ct);
        }
        catch (SecretNotFoundException)
        {
            // A plan without its secret can never be verified: refuse, and say so loudly, since every
            // event of that plan is now being turned away (POK retries twice, then marks it failed).
            logger.LogError("POK subscription webhook refused: no webhook secret stored for plan {PlanRowId}", plan.Id);
            return PokWebhookReceipt.Rejected;
        }
        // An unavailable secrets store propagates (503): POK counts it as a failed delivery and retries.

        if (!PokWebhookSignature.IsValid(command.RawBody, command.SignatureHeader, secret, clock.GetUtcNow()))
        {
            logger.LogWarning("POK subscription webhook refused: signature mismatch or stale timestamp for plan {PlanRowId}", plan.Id);
            return PokWebhookReceipt.Rejected;
        }

        if (await db.PokSubscriptionEvents.AnyAsync(e => e.EventId == envelope.EventId, ct))
            return PokWebhookReceipt.Duplicate;

        PokSubscriptionEvent stored = new()
        {
            EventId = envelope.EventId,
            EventType = envelope.Type,
            PokSubscriptionId = envelope.SubscriptionId,
            PokPlanId = envelope.PlanId,
            SubscriptionStatus = envelope.Status,
            EventCreatedAt = envelope.CreatedAt,
            ReceivedAt = now,
            RawBody = Encoding.UTF8.GetString(command.RawBody)
        };
        db.PokSubscriptionEvents.Add(stored);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost a race with a concurrent delivery of the same event (unique EventId index)? Then it's a
            // duplicate; anything else is a real failure (POK retries).
            if (!await db.PokSubscriptionEvents.AsNoTracking().AnyAsync(e => e.EventId == envelope.EventId, ct))
                throw;
            return PokWebhookReceipt.Duplicate;
        }

        logger.LogInformation("POK subscription event {EventType} {PokEventId} stored", envelope.Type, envelope.EventId);

        // W1 S2: processed after the 2xx, in a Hangfire job (only once the row is saved, so the job can find it).
        jobs.EnqueuePokSubscriptionEvent(stored.Id);
        return PokWebhookReceipt.Stored;
    }

    private readonly record struct Envelope(
        string EventId, string Type, DateTime CreatedAt, string SubscriptionId, string PlanId, string? Status);

    private static bool TryReadEnvelope(byte[] body, DateTime receivedAt, out Envelope envelope)
    {
        envelope = default;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryString(root, "id", out string id)
                || !TryString(root, "type", out string type)
                || !type.StartsWith("subscription.", StringComparison.Ordinal)
                || !root.TryGetProperty("data", out JsonElement data) || data.ValueKind != JsonValueKind.Object
                || !data.TryGetProperty("subscription", out JsonElement sub) || sub.ValueKind != JsonValueKind.Object
                || !TryString(sub, "id", out string subscriptionId)
                || !TryString(sub, "planId", out string planId))
                return false;

            DateTime createdAt = TryString(root, "createdAt", out string created)
                && DateTime.TryParse(created, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime parsed)
                ? DateTime.SpecifyKind(parsed, DateTimeKind.Utc)
                : receivedAt;

            string? status = TryString(sub, "status", out string s) ? s : null;
            // Column limits (see PokSubscriptionEventConfiguration): anything longer is not a real POK event.
            if (id.Length > 64 || type.Length > 64 || subscriptionId.Length > 64 || planId.Length > 64 || status?.Length > 32)
                return false;

            envelope = new Envelope(id, type, createdAt, subscriptionId, planId, status);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool TryString(JsonElement e, string name, out string value)
    {
        value = string.Empty;
        if (!e.TryGetProperty(name, out JsonElement v) || v.ValueKind != JsonValueKind.String)
            return false;
        value = v.GetString() ?? string.Empty;
        return value.Length > 0;
    }
}
