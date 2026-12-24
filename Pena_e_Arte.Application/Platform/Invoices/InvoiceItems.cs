using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Platform.Invoices;

/// <summary>RUN17 (D3): where an item to invoice stands.</summary>
public enum InvoiceItemStatus
{
    Due,
    Overdue,
    Issued,
    NotNeeded,
}

/// <summary>RUN17: the fiscal deadlines and the Tirana calendar the invoices follow.</summary>
public static class InvoiceDeadlines
{
    public const string TiraneTimeZoneId = "Europe/Tirane";

    /// <summary>A prepayment must be invoiced within 72 hours of receipt.</summary>
    public static readonly TimeSpan IssueWithin = TimeSpan.FromHours(72);

    /// <summary>The daily reminder names items due within this window, and overdue ones.</summary>
    public static readonly TimeSpan DueSoonWindow = TimeSpan.FromHours(24);

    private static readonly TimeZoneInfo Tirane = TimeZoneInfo.FindSystemTimeZoneById(TiraneTimeZoneId);

    public static DateTime ToTirane(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Tirane);

    public static DateOnly TiraneDate(DateTime utc) => DateOnly.FromDateTime(ToTirane(utc));

    /// <summary>00:00 Tirana on the day <paramref name="utc"/> falls on, as UTC. Midnight is never in a DST gap.</summary>
    public static DateTime TiraneDayStartUtc(DateTime utc) =>
        TimeZoneInfo.ConvertTimeToUtc(TiraneDate(utc).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified), Tirane);

    /// <summary>The same time of day in Tirana, <paramref name="days"/> days later, as UTC. A time that a change to summer
    /// time skips moves on by that hour.</summary>
    public static DateTime AddTiraneDays(DateTime utc, int days)
    {
        DateTime local = DateTime.SpecifyKind(ToTirane(utc).AddDays(days), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(Tirane.IsInvalidTime(local) ? local.AddHours(1) : local, Tirane);
    }

    /// <summary>A Tirana calendar month as a half-open UTC range.</summary>
    public static (DateTime FromUtc, DateTime ToUtc) TiraneMonthUtc(int year, int month)
    {
        DateTime start = new(year, month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return (TimeZoneInfo.ConvertTimeToUtc(start, Tirane), TimeZoneInfo.ConvertTimeToUtc(start.AddMonths(1), Tirane));
    }

    /// <summary>
    /// RUN18 add-on (CASH-INVOICE-TIMING, D2): when the invoice is due. A cash payment gets a cash invoice fiscalised at the
    /// moment of payment, so it is due at once (the receipt time itself). Every other item (a card charge, a refund, a
    /// bank transfer, and a manual activation whose method was not recorded) is due within <see cref="IssueWithin"/>.
    /// </summary>
    public static DateTime DueByOf(DateTime receivedAt, ManualPaymentMethod? paymentMethod) =>
        paymentMethod == ManualPaymentMethod.Cash ? receivedAt : receivedAt + IssueWithin;

    /// <summary>Issued, not needed, or due until <paramref name="dueBy"/> and overdue after it. A cash item (due at
    /// once) is therefore overdue as soon as it exists without an NIVF (D4).</summary>
    public static InvoiceItemStatus StatusOf(DateTime dueBy, FiscalInvoiceRecord? record, bool isTestStudio, DateTime now)
    {
        if (record?.Nivf is not null)
            return InvoiceItemStatus.Issued;
        if (record?.NotNeeded ?? isTestStudio)
            return InvoiceItemStatus.NotNeeded;
        return now > dueBy ? InvoiceItemStatus.Overdue : InvoiceItemStatus.Due;
    }
}

/// <summary>One item that needs a fiscal invoice, with what the list and the reminders show. Amounts are positive; a
/// <see cref="FiscalInvoiceSourceKind.Refund"/> is a corrective invoice for <see cref="CorrectsSourceId"/>.</summary>
public sealed record InvoiceItem(
    FiscalInvoiceSourceKind Kind,
    Guid SourceId,
    Guid StudioId,
    string StudioName,
    bool IsTestStudio,
    DateTime ReceivedAt,
    DateTime DueBy,
    InvoiceItemStatus Status,
    decimal Amount,
    string Currency,
    Guid? PlanId,
    string? PlanName,
    BillingInterval? Interval,
    DateTime? PeriodStart,
    Guid? CorrectsSourceId,
    string? CorrectsNivf,
    decimal? AmountLek,
    decimal? Rate,
    DateOnly? RateDate,
    FiscalInvoiceRecord? Record,
    ManualPaymentMethod? PaymentMethod = null);

/// <summary>
/// RUN17 (D3): builds the items to invoice from the three sources: each succeeded POK charge
/// (<see cref="SubscriptionInvoicePayment"/>), each paid refund (<see cref="SubscriptionRefund"/>, a corrective invoice)
/// and each paid manual activation (its revenue ledger row). A fixed number of queries whatever the row count (no N+1):
/// three source reads, then one batch each for the paid months, subscriptions, studios, plans, records and rates.
/// </summary>
public static class InvoiceItemsLoader
{
    /// <summary>The ledger rows a manual activation writes (<see cref="ActivateSubscriptionManuallyHandler"/>).</summary>
    public const string ManualActivationSource = nameof(ActivateSubscriptionManuallyHandler);

    /// <summary>How far back a euro item looks for a Bank of Albania rate (weekends, holidays).</summary>
    private const int RateLookbackDays = 14;

    private sealed record Source(
        FiscalInvoiceSourceKind Kind, Guid Id, Guid StudioId, Guid? SubscriptionId, DateTime ReceivedAt, decimal Amount,
        string Currency, Guid? PlanId, BillingInterval? Interval, DateTime? PeriodStart, Guid? CorrectsSourceId,
        ManualPaymentMethod? PaymentMethod = null);

    private sealed record SubscriptionPlan(Guid Id, Guid? PlanId, BillingInterval Interval);

    /// <param name="fromUtc">Received at or after (inclusive); null = no lower bound.</param>
    /// <param name="toUtc">Received before (exclusive); null = no upper bound.</param>
    /// <param name="openOnly">Leave out items already issued or marked not needed (in SQL), so the open list doesn't grow
    /// with history. A test studio's items, not needed by default, are left out after loading.</param>
    public static async Task<List<InvoiceItem>> LoadAsync(
        IAppDbContext db, DateTime now, DateTime? fromUtc, DateTime? toUtc, bool openOnly, CancellationToken ct)
    {
        // SubscriptionInvoicePayment, SubscriptionRefund, SubscriptionRevenueEvent, FiscalInvoiceRecord, Studio, Plan and
        // ExchangeRate carry no tenant query filter (platform scope): no IgnoreQueryFilters needed for them.
        IQueryable<SubscriptionInvoicePayment> charges = db.SubscriptionInvoicePayments.AsNoTracking()
            .Where(p => p.PokChargeId != null && p.AmountPaid > 0m);
        if (fromUtc is { } chargeFrom) charges = charges.Where(p => p.PaidAt >= chargeFrom);
        if (toUtc is { } chargeTo) charges = charges.Where(p => p.PaidAt < chargeTo);
        if (openOnly)
            charges = charges.Where(p => !db.FiscalInvoiceRecords.Any(r => r.SourceId == p.Id && (r.Nivf != null || r.NotNeeded == true)));
        List<Source> sources = await charges
            .Select(p => new Source(
                FiscalInvoiceSourceKind.Charge, p.Id, p.StudioId, p.SubscriptionId, p.PaidAt, p.AmountPaid, p.Currency,
                p.PlanId, p.BillingInterval, p.PeriodStart, null))
            .ToListAsync(ct);

        IQueryable<SubscriptionRefund> refunds = db.SubscriptionRefunds.AsNoTracking()
            .Where(r => r.Status == RefundStatus.Succeeded && r.Amount > 0m);
        if (fromUtc is { } refundFrom) refunds = refunds.Where(r => (r.PaidAt ?? r.UpdatedAt ?? r.CreatedAt) >= refundFrom);
        if (toUtc is { } refundTo) refunds = refunds.Where(r => (r.PaidAt ?? r.UpdatedAt ?? r.CreatedAt) < refundTo);
        if (openOnly)
            refunds = refunds.Where(r => !db.FiscalInvoiceRecords.Any(f => f.SourceId == r.Id && (f.Nivf != null || f.NotNeeded == true)));
        sources.AddRange(await refunds
            .Select(r => new Source(
                FiscalInvoiceSourceKind.Refund, r.Id, r.StudioId, r.SubscriptionId, r.PaidAt ?? r.UpdatedAt ?? r.CreatedAt,
                r.Amount, r.Currency, null, null, null, r.SubscriptionInvoicePaymentId))
            .ToListAsync(ct));

        IQueryable<SubscriptionRevenueEvent> manual = db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => e.Source == ManualActivationSource && e.MrrAfter > 0m);
        if (fromUtc is { } manualFrom) manual = manual.Where(e => e.OccurredAt >= manualFrom);
        if (toUtc is { } manualTo) manual = manual.Where(e => e.OccurredAt < manualTo);
        if (openOnly)
            manual = manual.Where(e => !db.FiscalInvoiceRecords.Any(f => f.SourceId == e.Id && (f.Nivf != null || f.NotNeeded == true)));
        sources.AddRange(await manual
            .Select(e => new Source(
                FiscalInvoiceSourceKind.ManualActivation, e.Id, e.StudioId, null, e.OccurredAt, e.MrrAfter, e.Currency,
                e.PlanId, e.Interval ?? BillingInterval.Monthly, e.OccurredAt, null, e.PaymentMethod))
            .ToListAsync(ct));

        if (sources.Count == 0)
            return [];

        // CASH-PLANS: the invoice names the month that was paid for. For the next month of the same plan that is the one
        // after the last, not a month from the day the payment was recorded.
        List<Guid> paidByHand = sources
            .Where(s => s.Kind == FiscalInvoiceSourceKind.ManualActivation).Select(s => s.StudioId).Distinct().ToList();
        List<SubscriptionRevenueEvent> ledger = await db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => paidByHand.Contains(e.StudioId))
            .ToListAsync(ct);
        Dictionary<Guid, DateTime> starts = ManualPaymentPeriod.StartsOf(ledger, ManualActivationSource);
        sources = sources
            .Select(s => starts.TryGetValue(s.Id, out DateTime start) ? s with { PeriodStart = start } : s)
            .ToList();

        List<Guid> studioIds = sources.Select(s => s.StudioId).Distinct().ToList();
        Dictionary<Guid, string> studioNames = await db.Studios.AsNoTracking()
            .Where(s => studioIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        // A charge recorded before RUN17, and a refund, name the subscription's plan (one batch, no navigation join).
        List<Guid> subscriptionIds = sources
            .Where(s => s.PlanId is null && s.SubscriptionId is not null).Select(s => s.SubscriptionId!.Value).Distinct().ToList();
        Dictionary<Guid, SubscriptionPlan> subscriptions = subscriptionIds.Count == 0
            ? []
            : await db.Subscriptions.AsNoTracking()
                .Where(s => subscriptionIds.Contains(s.Id))
                .Select(s => new SubscriptionPlan(s.Id, s.PlanId, s.BillingInterval))
                .ToDictionaryAsync(s => s.Id, ct);
        sources = sources
            .Select(s => s.PlanId is null && s.SubscriptionId is { } subId && subscriptions.TryGetValue(subId, out SubscriptionPlan? sub)
                ? s with { PlanId = sub.PlanId, Interval = s.Interval ?? sub.Interval }
                : s)
            .ToList();

        List<Guid> planIds = sources.Where(s => s.PlanId is not null).Select(s => s.PlanId!.Value).Distinct().ToList();
        Dictionary<Guid, string> planNames = planIds.Count == 0
            ? []
            : await db.Plans.AsNoTracking().Where(p => planIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        // The items' own records, and the charges a refund corrects (for the NIVF it names).
        List<Guid> recordIds = sources.Select(s => s.Id)
            .Concat(sources.Where(s => s.CorrectsSourceId is not null).Select(s => s.CorrectsSourceId!.Value))
            .Distinct().ToList();
        Dictionary<Guid, FiscalInvoiceRecord> records = await db.FiscalInvoiceRecords.AsNoTracking()
            .Where(r => recordIds.Contains(r.SourceId))
            .ToDictionaryAsync(r => r.SourceId, ct);

        // Euro items convert at the Bank of Albania rate of the day received (Tirana), or the last one before it.
        List<ExchangeRate> rates = [];
        List<DateOnly> euroDays = sources
            .Where(s => string.Equals(s.Currency, ReferenceAmount.BaseCurrency, StringComparison.OrdinalIgnoreCase))
            .Select(s => InvoiceDeadlines.TiraneDate(s.ReceivedAt)).ToList();
        if (euroDays.Count > 0)
        {
            DateOnly first = euroDays.Min().AddDays(-RateLookbackDays);
            DateOnly last = euroDays.Max();
            rates = await db.ExchangeRates.AsNoTracking()
                .Where(r => r.BaseCurrency == ReferenceAmount.BaseCurrency && r.QuoteCurrency == ReferenceAmount.ReferenceCurrency
                            && r.RateDate >= first && r.RateDate <= last)
                .OrderBy(r => r.RateDate)
                .ToListAsync(ct);
        }

        List<InvoiceItem> items = [];
        foreach (Source s in sources)
        {
            bool isTest = PlatformTestStudios.IsTest(s.StudioId);
            records.TryGetValue(s.Id, out FiscalInvoiceRecord? record);
            DateTime dueBy = InvoiceDeadlines.DueByOf(s.ReceivedAt, s.PaymentMethod);
            InvoiceItemStatus status = InvoiceDeadlines.StatusOf(dueBy, record, isTest, now);
            if (openOnly && status is not (InvoiceItemStatus.Due or InvoiceItemStatus.Overdue))
                continue;

            string currency = s.Currency.ToUpperInvariant();
            decimal? amountLek = null;
            decimal? rate = null;
            DateOnly? rateDate = null;
            if (currency == ReferenceAmount.ReferenceCurrency)
            {
                amountLek = s.Amount;
            }
            else if (currency == ReferenceAmount.BaseCurrency)
            {
                DateOnly day = InvoiceDeadlines.TiraneDate(s.ReceivedAt);
                ExchangeRate? found = rates.LastOrDefault(r => r.RateDate <= day);
                if (found is not null)
                {
                    rate = found.Rate;
                    rateDate = found.RateDate;
                    amountLek = Math.Round(s.Amount * found.Rate, 2, MidpointRounding.AwayFromZero);
                }
            }

            string? correctsNivf = s.CorrectsSourceId is { } chargeId && records.TryGetValue(chargeId, out FiscalInvoiceRecord? charge)
                ? charge.Nivf
                : null;

            items.Add(new InvoiceItem(
                s.Kind, s.Id, s.StudioId, studioNames.GetValueOrDefault(s.StudioId, string.Empty), isTest,
                s.ReceivedAt, dueBy, status, s.Amount, currency,
                s.PlanId, s.PlanId is { } planId ? planNames.GetValueOrDefault(planId) : null, s.Interval, s.PeriodStart,
                s.CorrectsSourceId, correctsNivf, amountLek, rate, rateDate, record, s.PaymentMethod));
        }

        return items.OrderBy(i => i.ReceivedAt).ThenBy(i => i.SourceId).ToList();
    }

    /// <summary>One item's studio and when it was received.</summary>
    public sealed record SourceRef(Guid StudioId, DateTime ReceivedAt);

    /// <summary>Finds one item's source: its studio and when it was received. Null when there is no such paid item.</summary>
    public static Task<SourceRef?> FindSourceAsync(
        IAppDbContext db, FiscalInvoiceSourceKind kind, Guid sourceId, CancellationToken ct) => kind switch
        {
            FiscalInvoiceSourceKind.Charge => db.SubscriptionInvoicePayments.AsNoTracking()
                .Where(p => p.Id == sourceId && p.PokChargeId != null && p.AmountPaid > 0m)
                .Select(p => new SourceRef(p.StudioId, p.PaidAt)).FirstOrDefaultAsync(ct),
            FiscalInvoiceSourceKind.Refund => db.SubscriptionRefunds.AsNoTracking()
                .Where(r => r.Id == sourceId && r.Status == RefundStatus.Succeeded && r.Amount > 0m)
                .Select(r => new SourceRef(r.StudioId, r.PaidAt ?? r.UpdatedAt ?? r.CreatedAt)).FirstOrDefaultAsync(ct),
            FiscalInvoiceSourceKind.ManualActivation => db.SubscriptionRevenueEvents.AsNoTracking()
                .Where(e => e.Id == sourceId && e.Source == ManualActivationSource && e.MrrAfter > 0m)
                .Select(e => new SourceRef(e.StudioId, e.OccurredAt)).FirstOrDefaultAsync(ct),
            _ => Task.FromResult<SourceRef?>(null),
        };
}
