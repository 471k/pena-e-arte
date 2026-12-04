using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Payments.Commands;

/// <summary>
/// The owner unlinks the studio's own POK merchant account (the reverse of <see cref="ConnectPokAccountCommand"/>):
/// the credential reference and the merchant id go, the studio's saved client cards are removed, and the key pair is
/// deleted from the secrets store. Refused while card money is still in progress (<see cref="PokDisconnectImpact"/>);
/// paid card payments POK can still refund need the owner to confirm their number first, because after this only POK
/// Business can refund them. Only the studio's own card-deposit connection: the platform's POK subscription merchants
/// (PokSubscriptions) are not touched.
/// </summary>
/// <param name="ConfirmRefundableCount">The number of refundable card payments the owner saw and accepted; null when
/// the page had none to show.</param>
public record DisconnectPokAccountCommand(Guid StudioId, int? ConfirmRefundableCount) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.PokAccountDisconnected;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => StudioId;

    /// <summary>Set by the handler: false for an already-disconnected studio, so the repeat writes no audit entry.</summary>
    public bool Disconnected { get; set; }
    public bool ShouldAudit => Disconnected;

    /// <summary>Counts for the audit entry, set by the handler (numbers only, never client details).</summary>
    public int RefundableCount { get; set; }
    public int SavedCardsRemoved { get; set; }
}

public class DisconnectPokAccountHandler(
    IAppDbContext db, ISecretsProvider secrets, IPokTokenCache tokenCache, TimeProvider clock,
    ILogger<DisconnectPokAccountHandler> logger)
    : IRequestHandler<DisconnectPokAccountCommand>
{
    public async Task Handle(DisconnectPokAccountCommand command, CancellationToken ct)
    {
        Studio studio = await db.Studios.FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), command.StudioId);
        StudioCredentialRef? credentialRef = await db.StudioCredentialRefs
            .FirstOrDefaultAsync(c => c.StudioId == command.StudioId && c.Provider == CredentialProvider.Pok, ct);

        // Idempotent: nothing left to remove → 204, nothing written, no audit entry.
        if (studio.PokMerchantId is null && credentialRef is null)
            return;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        PokDisconnectImpact impact = await PokDisconnectImpact.ComputeAsync(db, command.StudioId, now, ct);
        if (impact.InProgress > 0)
            throw new PokPaymentsInProgressException(impact.InProgress);
        if (impact.Refundable > 0 && command.ConfirmRefundableCount != impact.Refundable)
            throw new PokDisconnectConfirmationRequiredException(impact.Refundable, impact.SavedCards);

        List<SavedPaymentMethod> savedCards = await db.SavedPaymentMethods
            .Where(s => s.StudioId == command.StudioId && s.DeletedAt == null)
            .ToListAsync(ct);
        foreach (SavedPaymentMethod card in savedCards)
        {
            card.DeletedAt = now;
            card.UpdatedAt = now;
        }

        string secretPath = credentialRef?.SecretPath ?? $"studios/{command.StudioId}/pok";
        if (credentialRef is not null)
            db.StudioCredentialRefs.Remove(credentialRef);
        studio.PokMerchantId = null;
        await db.SaveChangesAsync(ct);

        command.Disconnected = true;
        command.RefundableCount = impact.Refundable;
        command.SavedCardsRemoved = savedCards.Count;

        // MySQL first, then the secrets store, and NO revert if the delete fails: the opposite of connect. Nothing reads
        // a studio's keys without its credential reference (PokConnectionCheck, PokAuthClient), so a secret left behind
        // is never used and the studio is safely disconnected either way. Reverting would put back a connection the
        // owner asked to remove. The error log (studio id + path, never a value) and the secrets store's own health
        // alerting surface the leftover for clean-up.
        try
        {
            await secrets.DeleteSecretAsync(secretPath, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(
                "POK disconnected for studio {StudioId}, but its keys could not be deleted from the secrets store at {SecretPath} ({ErrorType}); nothing reads them any more",
                command.StudioId, secretPath, ex.GetType().Name);
        }

        // Nothing can use the cached token now (every POK call resolves the credential reference first), but a later
        // connect to another POK business mustn't inherit it.
        await tokenCache.ForgetAsync(command.StudioId, ct);

        logger.LogInformation(
            "POK disconnected for studio {StudioId}: {SavedCards} saved card(s) removed, {Refundable} refundable card payment(s) left to POK Business",
            command.StudioId, savedCards.Count, impact.Refundable);
    }
}
