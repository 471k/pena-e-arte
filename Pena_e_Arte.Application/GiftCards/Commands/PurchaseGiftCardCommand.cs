using System.Security.Cryptography;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.GiftCards.Commands;

/// <summary>
/// Structural clone of CreateDepositPaymentCommand's provider-interaction pattern: auth hold now,
/// webhook/reconciliation confirms later, capture happens there. Correction to the original P1
/// backlog spec — the deleted IStripePaymentService never existed as a callable interface here;
/// IPaymentProvider (currently NullPaymentProvider, failing closed until POK lands) is the only
/// correct pattern, same as every other client-facing card payment in this codebase. See
/// architecture.md Decisions Log.
/// </summary>
public record PurchaseGiftCardCommand(PurchaseGiftCardRequest Request) : IRequest<PurchaseGiftCardResponse>;

public class PurchaseGiftCardHandler(
    IAppDbContext db, IPaymentProvider paymentProvider, IReferenceAmountSnapshotter referenceAmounts)
    : IRequestHandler<PurchaseGiftCardCommand, PurchaseGiftCardResponse>
{
    public async Task<PurchaseGiftCardResponse> Handle(PurchaseGiftCardCommand command, CancellationToken ct)
    {
        // First, before the studio is read: while sales are off the refusal is the same for every slug.
        GiftCardAndPackageSalesGuard.EnsureOnSale(paymentProvider);

        PurchaseGiftCardRequest req = command.Request;

        Studio studio = await db.GetPublishedStudioBySlugAsync(req.StudioSlug, ct)
            ?? throw new NotFoundException(nameof(Studio), req.StudioSlug);

        CardCurrencyGuard.EnsureSupported(paymentProvider, studio.Currency);
        if (!CurrencyCatalog.HasAtMostMinorUnits(req.Amount, studio.Currency))
            throw new BusinessRuleViolationException($"Amount has more decimal places than {studio.Currency} allows.");
        decimal amount = CurrencyCatalog.Round(req.Amount, studio.Currency);

        string code = await GenerateUniqueCodeAsync(studio.Id, ct);
        Guid giftCardId = Guid.NewGuid();

        (string providerReferenceId, string clientToken) = await paymentProvider.CreatePaymentHoldAsync(
            new PaymentHoldRequest(studio.Id, giftCardId, amount, studio.Currency), ct);

        GiftCard giftCard = new()
        {
            Id = giftCardId,
            StudioId = studio.Id,
            Code = code,
            InitialBalance = amount,
            RemainingBalance = amount,
            Currency = studio.Currency,
            PurchaserEmail = req.PurchaserEmail,
            RecipientEmail = req.RecipientEmail,
            Status = GiftCardStatus.Pending,
            ProviderReferenceId = providerReferenceId,
            ClientToken = clientToken,
            Provider = "pok",
        };
        await referenceAmounts.FreezeAsync(giftCard, studio.CountryCode, studio.Currency, amount, ct);

        db.GiftCards.Add(giftCard);
        await db.SaveChangesAsync(ct);

        return new PurchaseGiftCardResponse(giftCard.Id, clientToken, giftCard.Status.ToString());
    }

    // 12-char base32 (Crockford-style, no ambiguous 0/O/1/I/L) — collision-checked per studio via
    // the (StudioId, Code) unique index; regenerates on the rare collision rather than failing.
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    private async Task<string> GenerateUniqueCodeAsync(Guid studioId, CancellationToken ct)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            char[] chars = new char[12];
            for (int i = 0; i < chars.Length; i++)
                chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            string candidate = new(chars);

            bool exists = await db.GiftCards.IgnoreQueryFilters()
                .AnyAsync(g => g.StudioId == studioId && g.Code == candidate, ct);
            if (!exists) return candidate;
        }

        throw new InvalidOperationException("Could not generate a unique gift card code.");
    }
}
