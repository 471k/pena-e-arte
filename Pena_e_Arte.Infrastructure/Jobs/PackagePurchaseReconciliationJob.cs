using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Same shape as GiftCardReconciliationJob — a small parallel job, not a branch inside
/// PaymentReconciliationJob (see that job's own doc comment for why). Confirms a not-yet-confirmed
/// package purchase (ConfirmedAt == null) once the provider hold succeeds, granting the purchased
/// SessionCount.
/// </summary>
public class PackagePurchaseReconciliationJob(IAppDbContext db, IPaymentProvider paymentProvider, ILogger<PackagePurchaseReconciliationJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        List<PackagePurchase> pending = await db.PackagePurchases
            .IgnoreQueryFilters()
            .Include(p => p.Package)
            .Where(p => p.ConfirmedAt == null
                     && p.ProviderReferenceId != ""
                     && p.DeletedAt == null
                     // A studio that disconnected POK has no keys to ask with. Disconnecting is refused while a
                     // purchase can still be paid (PokDisconnectImpact), so only an expired, abandoned order is left.
                     && db.Studios.Any(s => s.Id == p.StudioId && s.PokMerchantId != null))
            .ToListAsync(ct);

        int confirmed = 0;
        int failed = 0;
        foreach (PackagePurchase purchase in pending)
        {
            try
            {
                PaymentProviderStatus? status = await paymentProvider.GetStatusAsync(
                    purchase.StudioId, purchase.ProviderReferenceId, ct);
                if (status == PaymentProviderStatus.Captured)
                {
                    purchase.SessionsRemaining = purchase.Package.SessionCount;
                    purchase.ConfirmedAt = DateTime.UtcNow;
                    purchase.UpdatedAt = DateTime.UtcNow;
                    confirmed++;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One studio's provider failure must not abort reconciliation for every other
                // studio's package purchases in this batch — log and move on, picked up on the next run.
                logger.LogError(ex, "Failed to reconcile package purchase {PurchaseId} for studio {StudioId}.", purchase.Id, purchase.StudioId);
                failed++;
            }
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "PackagePurchaseReconciliationJob checked {Checked} unconfirmed purchase(s): {Confirmed} confirmed, {Failed} failed to check",
            pending.Count, confirmed, failed);
    }
}
