using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Payments;

/// <summary>
/// What disconnecting POK would affect for one studio. The tenant query filters scope every count; each also names the
/// studio and skips soft-deleted rows explicitly, so a caller outside a tenant scope can't count another studio's rows. The settings
/// card shows it before the owner confirms, and <see cref="Commands.DisconnectPokAccountHandler"/> enforces it, so the
/// two can't disagree.
/// <list type="bullet">
/// <item><b>In progress</b> (disconnect refused): card payments waiting for the client (Pending) or held (Captured)
/// with a POK order, gift cards still Pending on a POK order, and package purchases not yet confirmed, both minted in
/// the last <see cref="CardRefundWindow.OrderLifetimeMinutes"/> minutes. These are exactly the rows the reconciliation
/// jobs still settle with the studio's keys, so none can be stranded. Gift-card and package orders are minted without
/// an expiry, which POK sets to 24 hours by default (docs: Create an order, expiresAfterMinutes); after that the order
/// can't be paid, so an abandoned purchase doesn't block a disconnect forever. Pending card payments always count:
/// the payment reconciliation job cancels expired ones on POK, which needs the keys. Booth rent involves no card
/// charge (BoothRentCharge is a ledger row), so it isn't counted.</item>
/// <item><b>Refundable</b> (owner confirms): paid card payments POK can still refund (<see cref="CardRefundWindow.IsOpen"/>).
/// After the disconnect only POK Business can refund them.</item>
/// <item><b>Saved cards</b> (removed): every saved client card of the studio. A saved card belongs to the studio's POK
/// merchant (ADR-0001: one merchant per studio), and with no keys left none can be charged, whichever merchant it was
/// saved under.</item>
/// </list>
/// </summary>
public sealed record PokDisconnectImpact(int InProgress, int Refundable, int SavedCards)
{
    public static async Task<PokDisconnectImpact> ComputeAsync(IAppDbContext db, Guid studioId, DateTime nowUtc, CancellationToken ct)
    {
        DateTime orderCutoff = nowUtc.AddMinutes(-CardRefundWindow.OrderLifetimeMinutes);

        int payments = await db.Payments.CountAsync(p =>
            p.StudioId == studioId && p.DeletedAt == null
            && (p.Status == PaymentStatus.Pending || p.Status == PaymentStatus.Captured)
            && p.Method == ClientPaymentMethod.Card
            && p.ProviderReferenceId != null, ct);
        int giftCards = await db.GiftCards.CountAsync(g =>
            g.StudioId == studioId && g.DeletedAt == null
            && g.Status == GiftCardStatus.Pending && g.ProviderReferenceId != null && g.CreatedAt >= orderCutoff, ct);
        int packages = await db.PackagePurchases.CountAsync(p =>
            p.StudioId == studioId && p.DeletedAt == null
            && p.ConfirmedAt == null && p.ProviderReferenceId != "" && p.CreatedAt >= orderCutoff, ct);

        // PaidAt is never before the order's anchor, so a payment paid more than the window ago is closed; the exact
        // anchor rule runs in memory on what is left.
        DateTime paidCutoff = nowUtc.AddDays(-CardRefundWindow.PokRefundWindowDays);
        List<Payment> paid = await db.Payments
            .AsNoTracking()
            .Where(p => p.StudioId == studioId && p.DeletedAt == null
                && p.Status == PaymentStatus.Paid
                && p.Method == ClientPaymentMethod.Card
                && p.ProviderReferenceId != null
                && (p.PaidAt == null || p.PaidAt >= paidCutoff))
            .ToListAsync(ct);
        int refundable = paid.Count(p => CardRefundWindow.IsOpen(p, nowUtc));

        int savedCards = await db.SavedPaymentMethods.CountAsync(s => s.StudioId == studioId && s.DeletedAt == null, ct);

        return new PokDisconnectImpact(payments + giftCards + packages, refundable, savedCards);
    }
}
