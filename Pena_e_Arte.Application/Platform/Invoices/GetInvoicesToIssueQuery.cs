using System.Globalization;
using System.Security.Cryptography;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Invoices;

/// <summary>
/// GET /api/v1/platform/invoices-to-issue (AdminOnly, RUN17 D3): one row per item that needs a fiscal invoice, oldest
/// first. <see cref="Status"/>: "Open" (due and overdue), "Due", "Overdue", "Issued" or "NotNeeded"; none = all.
/// <see cref="Month"/>: "yyyy-MM", a Tirana calendar month of receipt; none = all time. The only place a full personal
/// number is returned (D2), and only on a due or overdue row.
/// </summary>
public record GetInvoicesToIssueQuery(string? Status = null, string? Month = null) : IRequest<InvoicesToIssueResponse>
{
    public const string OpenStatus = "Open";
    public const string MonthFormat = "yyyy-MM";

    public static bool TryParseMonth(string? month, out DateOnly firstDay) =>
        DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out firstDay);
}

public class GetInvoicesToIssueValidator : AbstractValidator<GetInvoicesToIssueQuery>
{
    public static readonly IReadOnlyList<string> Statuses =
        [GetInvoicesToIssueQuery.OpenStatus, .. Enum.GetNames<InvoiceItemStatus>()];

    public GetInvoicesToIssueValidator()
    {
        RuleFor(q => q.Status)
            .Must(s => string.IsNullOrEmpty(s) || Statuses.Contains(s, StringComparer.Ordinal))
            .WithMessage("Status must be one of: " + string.Join(", ", Statuses) + ".");
        RuleFor(q => q.Month)
            .Must(m => string.IsNullOrEmpty(m) || GetInvoicesToIssueQuery.TryParseMonth(m, out _))
            .WithMessage("Month must look like 2026-12.");
    }
}

public class GetInvoicesToIssueHandler(
    IAppDbContext db,
    IPersonalNumberProtector protector,
    TimeProvider clock,
    ILogger<GetInvoicesToIssueHandler> logger)
    : IRequestHandler<GetInvoicesToIssueQuery, InvoicesToIssueResponse>
{
    public async Task<InvoicesToIssueResponse> Handle(GetInvoicesToIssueQuery query, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime? from = null;
        DateTime? to = null;
        if (GetInvoicesToIssueQuery.TryParseMonth(query.Month, out DateOnly firstDay))
            (from, to) = InvoiceDeadlines.TiraneMonthUtc(firstDay.Year, firstDay.Month);

        bool openOnly = query.Status is GetInvoicesToIssueQuery.OpenStatus or nameof(InvoiceItemStatus.Due) or nameof(InvoiceItemStatus.Overdue);
        List<InvoiceItem> items = await InvoiceItemsLoader.LoadAsync(db, now, from, to, openOnly, ct);

        InvoiceCountsResponse counts = new(
            items.Count(i => i.Status == InvoiceItemStatus.Due),
            items.Count(i => i.Status == InvoiceItemStatus.Overdue),
            items.Count(i => i.Status == InvoiceItemStatus.Issued),
            items.Count(i => i.Status == InvoiceItemStatus.NotNeeded));

        if (!string.IsNullOrEmpty(query.Status) && query.Status != GetInvoicesToIssueQuery.OpenStatus)
        {
            InvoiceItemStatus wanted = Enum.Parse<InvoiceItemStatus>(query.Status);
            items = items.Where(i => i.Status == wanted).ToList();
        }

        Dictionary<Guid, StudioBillingDetails> details = await LoadDetailsAsync(items, ct);
        List<InvoiceToIssueResponse> rows = items
            .Select(i => Map(i, details.GetValueOrDefault(i.StudioId)))
            .ToList();
        return new InvoicesToIssueResponse(rows, counts);
    }

    private async Task<Dictionary<Guid, StudioBillingDetails>> LoadDetailsAsync(List<InvoiceItem> items, CancellationToken ct)
    {
        List<Guid> studioIds = items.Where(i => i.Status != InvoiceItemStatus.Issued).Select(i => i.StudioId).Distinct().ToList();
        if (studioIds.Count == 0)
            return [];

        // IgnoreQueryFilters approved: usage #65, the admin's invoice list reads the business details of the studios on it
        // (one batch). Soft-deleted rows are excluded explicitly. See architecture.md.
        return await db.StudioBillingDetails.IgnoreQueryFilters().AsNoTracking()
            .Where(d => studioIds.Contains(d.StudioId) && d.DeletedAt == null)
            .ToDictionaryAsync(d => d.StudioId, ct);
    }

    private InvoiceToIssueResponse Map(InvoiceItem item, StudioBillingDetails? current)
    {
        FiscalInvoiceRecord? record = item.Record;
        InvoiceBuyerResponse buyer = item.Status == InvoiceItemStatus.Issued && record is not null
            ? FromRecord(record)
            : FromDetails(item, current);

        DateTime? periodEnd = item.PeriodStart is { } start && item.Interval is { } interval
            ? (interval == BillingInterval.Yearly ? start.AddYears(1) : start.AddMonths(1))
            : null;

        return new InvoiceToIssueResponse(
            item.Kind.ToString(), item.SourceId, item.StudioId, item.StudioName, item.IsTestStudio,
            item.ReceivedAt, item.DueBy, item.Status.ToString(), buyer,
            item.PlanName, item.Interval?.ToString(), item.PeriodStart, periodEnd,
            item.Amount, item.Currency, item.AmountLek, item.Rate, item.RateDate,
            item.CorrectsSourceId, item.CorrectsNivf,
            record?.Nivf, record?.IssuedOn, record?.RecordedAt,
            item.Status == InvoiceItemStatus.NotNeeded ? record?.NotNeededReason ?? DefaultNotNeededReason(item) : null,
            item.PaymentMethod?.ToString());
    }

    private static string? DefaultNotNeededReason(InvoiceItem item) => item.IsTestStudio ? "Test studio" : null;

    private static InvoiceBuyerResponse FromRecord(FiscalInvoiceRecord record) => new(
        IsComplete: true, FromIssuedRecord: true, record.BuyerName, record.BuyerAddress,
        record.BuyerNipt is not null ? "Nipt" : record.BuyerPersonalNumberLast3 is not null ? "PersonalNumber" : "None",
        record.BuyerNipt, PersonalNumber: null, record.BuyerPersonalNumberLast3, PersonalNumberUnreadable: false);

    private InvoiceBuyerResponse FromDetails(InvoiceItem item, StudioBillingDetails? details)
    {
        if (details is null)
            return new InvoiceBuyerResponse(false, false, null, null, "None", null, null, null, false);

        string? personalNumber = null;
        bool unreadable = false;
        bool open = item.Status is InvoiceItemStatus.Due or InvoiceItemStatus.Overdue;
        if (open && details.Nipt is null && details.EncryptedPersonalNumber is not null)
        {
            try
            {
                personalNumber = protector.Unprotect(details.EncryptedPersonalNumber);
            }
            catch (CryptographicException ex)
            {
                // The key ring no longer holds the key it was written with. Ids only.
                unreadable = true;
                logger.LogWarning(ex, "A stored personal number could not be decrypted for studio {StudioId}", item.StudioId);
            }
        }

        return new InvoiceBuyerResponse(
            details.IsComplete, false, details.BillingName, FormatAddress(details),
            details.Nipt is not null ? "Nipt" : details.EncryptedPersonalNumber is not null ? "PersonalNumber" : "None",
            details.Nipt, personalNumber, details.Nipt is null ? details.PersonalNumberLast3 : null, unreadable);
    }

    public static string FormatAddress(StudioBillingDetails details) =>
        $"{details.AddressLine}, {details.City}, {details.CountryCode}";
}

/// <summary>GET /api/v1/platform/invoices-to-issue/count (AdminOnly): the admin menu's badge, items due or overdue.</summary>
public record GetInvoicesToIssueCountQuery : IRequest<InvoicesToIssueCountResponse>;

public class GetInvoicesToIssueCountValidator : AbstractValidator<GetInvoicesToIssueCountQuery>;

public class GetInvoicesToIssueCountHandler(IAppDbContext db, TimeProvider clock)
    : IRequestHandler<GetInvoicesToIssueCountQuery, InvoicesToIssueCountResponse>
{
    public async Task<InvoicesToIssueCountResponse> Handle(GetInvoicesToIssueCountQuery query, CancellationToken ct)
    {
        List<InvoiceItem> open = await InvoiceItemsLoader.LoadAsync(db, clock.GetUtcNow().UtcDateTime, null, null, openOnly: true, ct);
        return new InvoicesToIssueCountResponse(open.Count, open.Count(i => i.Status == InvoiceItemStatus.Overdue));
    }
}
