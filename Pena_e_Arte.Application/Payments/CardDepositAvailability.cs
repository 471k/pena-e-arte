using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Payments;

/// <summary>
/// Whether a studio can take a card deposit right now, and if not, why: the platform kill switch (C-13) and a
/// provider with auth/capture, then the studio's currency, then the studio's own POK connection (ADR-0001). One copy
/// of the facts GetPaymentCapabilitiesQuery reports to hide the Card option and that CardCurrencyGuard enforces before
/// a card order is minted. The 50-day card-deposit booking limit (CardRefundWindow) applies only when this says yes.
/// </summary>
public static class CardDepositAvailability
{
    /// <summary>Null when card deposits are possible, else one of <see cref="CardUnavailableReasons"/>.</summary>
    public static async Task<string?> UnavailableReasonAsync(
        IAppDbContext db, IPaymentProvider paymentProvider, Guid studioId, string currency, CancellationToken ct)
    {
        if (!paymentProvider.Capabilities.CardPaymentsEnabled || !paymentProvider.Capabilities.SupportsAuthCapture)
            return CardUnavailableReasons.ProviderDisabled;

        if (!paymentProvider.Capabilities.SupportedCurrencies.Contains(currency, StringComparer.OrdinalIgnoreCase))
            return CardUnavailableReasons.ProviderUnsupportedCurrency;

        (bool connected, _) = await PokConnectionCheck.ResolveAsync(db, studioId, ct);
        return connected ? null : CardUnavailableReasons.ProviderNotConnected;
    }

    /// <summary>True when the studio can take a card deposit right now.</summary>
    public static async Task<bool> IsPossibleAsync(
        IAppDbContext db, IPaymentProvider paymentProvider, Guid studioId, CancellationToken ct)
    {
        // Studio has no tenant query filter, so this also works on the anonymous guest path.
        string currency = await db.Studios
            .Where(s => s.Id == studioId)
            .Select(s => s.Currency)
            .SingleAsync(ct);
        return await UnavailableReasonAsync(db, paymentProvider, studioId, currency, ct) is null;
    }
}
