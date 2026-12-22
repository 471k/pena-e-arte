using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Packages.Commands;

/// <summary>
/// Same provider-interaction pattern as CreateDepositPaymentCommand/PurchaseGiftCardCommand:
/// auth hold now, PackagePurchaseReconciliationJob confirms later and grants SessionCount once
/// the provider hold succeeds — this handler never grants sessions itself.
/// </summary>
public record PurchasePackageCommand(PurchasePackageRequest Request) : IRequest<PurchasePackageResponse>;

public class PurchasePackageHandler(
    IAppDbContext db, ICurrentTenant tenant, ICurrentUser currentUser, IPaymentProvider paymentProvider,
    IReferenceAmountSnapshotter referenceAmounts)
    : IRequestHandler<PurchasePackageCommand, PurchasePackageResponse>
{
    public async Task<PurchasePackageResponse> Handle(PurchasePackageCommand command, CancellationToken ct)
    {
        GiftCardAndPackageSalesGuard.EnsureOnSale(paymentProvider);

        Client client = await db.FindClientForUserAsync(currentUser, ct)
            ?? throw new NotFoundException(nameof(Client), currentUser.UserId);

        Package package = await db.Packages
            .FirstOrDefaultAsync(p => p.Id == command.Request.PackageId && p.IsActive, ct)
            ?? throw new NotFoundException(nameof(Package), command.Request.PackageId);

        var studio = await db.Studios
            .Where(s => s.Id == tenant.StudioId)
            .Select(s => new { s.CountryCode, s.Currency })
            .SingleAsync(ct);
        string currency = studio.Currency;
        CardCurrencyGuard.EnsureSupported(paymentProvider, currency);

        Guid purchaseId = Guid.NewGuid();

        (string providerReferenceId, string clientToken) = await paymentProvider.CreatePaymentHoldAsync(
            new PaymentHoldRequest(tenant.StudioId, purchaseId, package.Price, currency), ct);

        PackagePurchase purchase = new()
        {
            Id = purchaseId,
            StudioId = tenant.StudioId,
            PackageId = package.Id,
            ClientId = client.Id,
            SessionsRemaining = 0,
            Amount = package.Price,
            Currency = currency,
            ProviderReferenceId = providerReferenceId,
            ClientToken = clientToken,
            Provider = "pok",
        };
        await referenceAmounts.FreezeAsync(purchase, studio.CountryCode, currency, purchase.Amount, ct);

        db.PackagePurchases.Add(purchase);
        await db.SaveChangesAsync(ct);

        return new PurchasePackageResponse(purchase.Id, clientToken);
    }
}
