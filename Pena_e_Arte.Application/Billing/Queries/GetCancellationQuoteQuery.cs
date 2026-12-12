using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Queries;

/// <summary>The quote an owner sees before confirming a cancellation — computed with the exact
/// same YearlyRefundCalculator that the cancel commands use, so the number shown is always the
/// number actually refunded. Monthly POK plans and cash-billed subscriptions report a zero-refund quote
/// (their cancellation policy is "no refund" by design, not an edge case of the formula).</summary>
public record GetCancellationQuoteQuery : IRequest<CancellationQuoteResponse>;

public class GetCancellationQuoteHandler(
    IAppDbContext db, ICurrentTenant tenant, IPokSubscriptionClient pok, TimeProvider clock, IFirstMonthRefund firstMonth,
    IBillingProviderSettings billing)
    : IRequestHandler<GetCancellationQuoteQuery, CancellationQuoteResponse>
{
    public async Task<CancellationQuoteResponse> Handle(GetCancellationQuoteQuery query, CancellationToken ct)
    {
        // W1 S4a/S4b: a POK card plan. Monthly: no refund, the plan runs to POK's period end. Yearly: ends now, with the
        // formula refund owed by bank transfer; 409 when that refund can't be worked out (the cancel refuses the same way,
        // so the dialog never offers a cancel the server would refuse).
        PokBilledSubscription billed = await PokBilledSubscription.LoadAsync(db, tenant.StudioId, ct);
        if (billed.BilledOnPok)
        {
            // W1 S4d (dormant): the first paid period comes back in full, and the plan ends now.
            if (firstMonth.Enabled && !billed.Subscription.CancelAtPeriodEnd
                && await CancellationQuotes.FirstMonthChargeAsync(
                    db, billed.Subscription.StudioId, billed.Subscription.BillingInterval, clock.GetUtcNow().UtcDateTime, ct) is { } first
                && first.SubscriptionId == billed.Subscription.Id)
            {
                return CancellationQuotes.BuildPokFirstMonth(
                    billed.Subscription.BillingInterval, first, clock.GetUtcNow().UtcDateTime).Response;
            }

            if (billed.Subscription.BillingInterval == BillingInterval.Yearly)
            {
                SubscriptionInvoicePayment? charge = await CancellationQuotes.LatestPokChargeAsync(db, billed.Subscription.Id, ct);
                return (CancellationQuotes.BuildPokYearly(charge, clock.GetUtcNow().UtcDateTime)
                        ?? throw new ConflictException(PokBilledSubscription.RefundCannotBeWorkedOut)).Response;
            }
            return CancellationQuotes.BuildPokMonthly(await PokAccessEndAsync(billed, ct)).Response;
        }

        Subscription subscription = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), tenant.StudioId);

        // Built by CancellationQuotes, the same builder the cancel command uses to check that the
        // quote it is about to honour is still this one (E05b-2). A plan not billed through POK (cash, transfer,
        // Free) reports a zero-refund quote: there is no refund formula for it.
        return CancellationQuotes.Build(subscription, DateTime.UtcNow).Response;
    }

    /// <summary>The stored period end, which every renewal moves forward. If it has already passed (a renewal that is
    /// past due, or a missed event), POK's own answer is read instead; when POK can't be reached, the stored date stands
    /// (the quote's access end is information, not part of what the cancel compares).</summary>
    private async Task<DateTime> PokAccessEndAsync(PokBilledSubscription billed, CancellationToken ct)
    {
        DateTime stored = billed.Subscription.CurrentPeriodEnd;
        // W9: with Billing:Provider = None, POK is never read; the stored date stands.
        if (stored > clock.GetUtcNow().UtcDateTime || billing.Provider != BillingProvider.Pok)
            return stored;
        try
        {
            PokSubscriptionInfo? info = await pok.GetSubscriptionAsync(billed.Merchant, billed.PokSubscriptionId, ct);
            return info?.CurrentPeriodEnd ?? stored;
        }
        catch (ServiceUnavailableException)
        {
            return stored;
        }
    }
}
