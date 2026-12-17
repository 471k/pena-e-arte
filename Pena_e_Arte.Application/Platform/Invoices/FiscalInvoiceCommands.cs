using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Invoices;

/// <summary>RUN17 (D4): the rules for an NIVF and its issue date, shared by recording and editing.</summary>
public static partial class FiscalInvoiceRules
{
    public const int NivfMinLength = 8;
    public const string NivfMessage = "Enter the NIVF from SelfCare: 8 to 64 letters, digits or hyphens.";
    public const string FutureDateMessage = "The issue date can't be in the future.";
    public const string BeforeReceiptMessage = "The issue date can't be before the payment was received.";

    [GeneratedRegex("^[A-Za-z0-9-]+$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex NivfShape();

    public static bool IsNivf(string? nivf)
    {
        string trimmed = nivf?.Trim() ?? string.Empty;
        return trimmed.Length is >= NivfMinLength and <= FiscalInvoiceRecord.NivfMaxLength && NivfShape().IsMatch(trimmed);
    }

    public static bool IsKind(string? kind) =>
        kind is not null && Enum.GetNames<FiscalInvoiceSourceKind>().Contains(kind, StringComparer.Ordinal);

    public static string KindMessage =>
        "Kind must be one of: " + string.Join(", ", Enum.GetNames<FiscalInvoiceSourceKind>()) + ".";

    public static bool IsNotInTheFuture(DateOnly issuedOn, TimeProvider clock) =>
        issuedOn <= InvoiceDeadlines.TiraneDate(clock.GetUtcNow().UtcDateTime);

    /// <summary>The item's source, or 404 when there is no such paid item.</summary>
    public static async Task<InvoiceItemsLoader.SourceRef> FindAsync(
        IAppDbContext db, FiscalInvoiceSourceKind kind, Guid sourceId, CancellationToken ct) =>
        await InvoiceItemsLoader.FindSourceAsync(db, kind, sourceId, ct)
        ?? throw new NotFoundException("Item to invoice", sourceId);

    public static void EnsureNotBeforeReceipt(DateOnly issuedOn, DateTime receivedAt)
    {
        if (issuedOn < InvoiceDeadlines.TiraneDate(receivedAt))
            throw new BusinessRuleViolationException(BeforeReceiptMessage);
    }
}

/// <summary>POST /api/v1/platform/invoices-to-issue/{kind}/{sourceId}/nivf (AdminOnly, RUN17 D4): the admin issued the
/// fiscal invoice on SelfCare and records its NIVF and issue date; the item becomes Issued. The buyer as invoiced (name,
/// address, NIPT, the last three characters of a personal number) is copied onto the record. An item that already has
/// an NIVF is refused (409): edit it instead.</summary>
public record RecordFiscalInvoiceCommand(string Kind, Guid SourceId, string Nivf, DateOnly IssuedOn)
    : IRequest, IAuditableCommand
{
    public Guid AuditedStudioId { get; set; }

    public string AuditAction => AuditActions.FiscalInvoiceRecorded;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => AuditedStudioId;
    public Guid? AuditStudioId => AuditedStudioId;
}

public class RecordFiscalInvoiceValidator : AbstractValidator<RecordFiscalInvoiceCommand>
{
    public RecordFiscalInvoiceValidator(TimeProvider clock)
    {
        RuleFor(c => c.Kind).Must(FiscalInvoiceRules.IsKind).WithMessage(FiscalInvoiceRules.KindMessage);
        RuleFor(c => c.SourceId).NotEmpty();
        RuleFor(c => c.Nivf).Must(FiscalInvoiceRules.IsNivf).WithMessage(FiscalInvoiceRules.NivfMessage);
        RuleFor(c => c.IssuedOn).Must(d => FiscalInvoiceRules.IsNotInTheFuture(d, clock)).WithMessage(FiscalInvoiceRules.FutureDateMessage);
    }
}

public class RecordFiscalInvoiceHandler(
    IAppDbContext db, ICurrentUser currentUser, TimeProvider clock, ILogger<RecordFiscalInvoiceHandler> logger)
    : IRequestHandler<RecordFiscalInvoiceCommand>
{
    public async Task Handle(RecordFiscalInvoiceCommand command, CancellationToken ct)
    {
        FiscalInvoiceSourceKind kind = Enum.Parse<FiscalInvoiceSourceKind>(command.Kind);
        InvoiceItemsLoader.SourceRef source = await FiscalInvoiceRules.FindAsync(db, kind, command.SourceId, ct);
        FiscalInvoiceRules.EnsureNotBeforeReceipt(command.IssuedOn, source.ReceivedAt);

        FiscalInvoiceRecord? record = await db.FiscalInvoiceRecords.FirstOrDefaultAsync(r => r.SourceId == command.SourceId, ct);
        if (record?.Nivf is not null)
            throw new ConflictException("This item already has an NIVF. Edit it instead.");

        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (record is null)
        {
            record = new FiscalInvoiceRecord { SourceKind = kind, SourceId = command.SourceId, StudioId = source.StudioId, CreatedAt = now };
            db.FiscalInvoiceRecords.Add(record);
        }

        // IgnoreQueryFilters approved: usage #65, the admin copies the invoiced studio's business details onto the record
        // (one row, by its studio id; soft-deleted rows excluded). See architecture.md.
        StudioBillingDetails? details = await db.StudioBillingDetails.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(d => d.StudioId == source.StudioId && d.DeletedAt == null, ct);
        record.BuyerName = details?.BillingName;
        record.BuyerAddress = details is null ? null : GetInvoicesToIssueHandler.FormatAddress(details);
        record.BuyerNipt = details?.Nipt;
        record.BuyerPersonalNumberLast3 = details?.Nipt is null ? details?.PersonalNumberLast3 : null;

        record.Nivf = command.Nivf.Trim();
        record.IssuedOn = command.IssuedOn;
        record.RecordedByUserId = currentUser.UserId;
        record.RecordedAt = now;
        record.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        command.AuditedStudioId = source.StudioId;
        logger.LogInformation("Fiscal invoice recorded for {SourceKind} {SourceId}, studio {StudioId}",
            kind, command.SourceId, source.StudioId);
    }
}

/// <summary>PUT /api/v1/platform/invoices-to-issue/{kind}/{sourceId}/nivf (AdminOnly, RUN17 D4): corrects a recorded
/// NIVF or issue date. Audited with the old and new values. The buyer copied when it was recorded stays.</summary>
public record EditFiscalInvoiceCommand(string Kind, Guid SourceId, string Nivf, DateOnly IssuedOn)
    : IRequest, IAuditableCommand
{
    public Guid AuditedStudioId { get; set; }
    public string? OldNivf { get; set; }
    public DateOnly? OldIssuedOn { get; set; }

    public string AuditAction => AuditActions.FiscalInvoiceNivfEdited;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => AuditedStudioId;
    public Guid? AuditStudioId => AuditedStudioId;
}

public class EditFiscalInvoiceValidator : AbstractValidator<EditFiscalInvoiceCommand>
{
    public EditFiscalInvoiceValidator(TimeProvider clock)
    {
        RuleFor(c => c.Kind).Must(FiscalInvoiceRules.IsKind).WithMessage(FiscalInvoiceRules.KindMessage);
        RuleFor(c => c.SourceId).NotEmpty();
        RuleFor(c => c.Nivf).Must(FiscalInvoiceRules.IsNivf).WithMessage(FiscalInvoiceRules.NivfMessage);
        RuleFor(c => c.IssuedOn).Must(d => FiscalInvoiceRules.IsNotInTheFuture(d, clock)).WithMessage(FiscalInvoiceRules.FutureDateMessage);
    }
}

public class EditFiscalInvoiceHandler(
    IAppDbContext db, ICurrentUser currentUser, TimeProvider clock, ILogger<EditFiscalInvoiceHandler> logger)
    : IRequestHandler<EditFiscalInvoiceCommand>
{
    public async Task Handle(EditFiscalInvoiceCommand command, CancellationToken ct)
    {
        FiscalInvoiceSourceKind kind = Enum.Parse<FiscalInvoiceSourceKind>(command.Kind);
        InvoiceItemsLoader.SourceRef source = await FiscalInvoiceRules.FindAsync(db, kind, command.SourceId, ct);
        FiscalInvoiceRules.EnsureNotBeforeReceipt(command.IssuedOn, source.ReceivedAt);

        FiscalInvoiceRecord record = await db.FiscalInvoiceRecords
            .FirstOrDefaultAsync(r => r.SourceId == command.SourceId && r.Nivf != null, ct)
            ?? throw new ConflictException("This item has no NIVF yet. Record it first.");

        command.OldNivf = record.Nivf;
        command.OldIssuedOn = record.IssuedOn;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        record.Nivf = command.Nivf.Trim();
        record.IssuedOn = command.IssuedOn;
        record.RecordedByUserId = currentUser.UserId;
        record.RecordedAt = now;
        record.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        command.AuditedStudioId = source.StudioId;
        logger.LogInformation("Fiscal invoice NIVF edited for {SourceKind} {SourceId}, studio {StudioId}",
            kind, command.SourceId, source.StudioId);
    }
}

/// <summary>PUT /api/v1/platform/invoices-to-issue/{kind}/{sourceId}/needed (AdminOnly, RUN17 D6): marks an item as not
/// needing an invoice (with a reason), or as needing one again; a test studio's items start as not needed. An issued
/// item can't be changed (409).</summary>
public record SetFiscalInvoiceNeededCommand(string Kind, Guid SourceId, bool Needed, string? Reason)
    : IRequest, IAuditableCommand
{
    public Guid AuditedStudioId { get; set; }

    public string AuditAction => AuditActions.FiscalInvoiceNeededChanged;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => AuditedStudioId;
    public Guid? AuditStudioId => AuditedStudioId;
}

public class SetFiscalInvoiceNeededValidator : AbstractValidator<SetFiscalInvoiceNeededCommand>
{
    public SetFiscalInvoiceNeededValidator()
    {
        RuleFor(c => c.Kind).Must(FiscalInvoiceRules.IsKind).WithMessage(FiscalInvoiceRules.KindMessage);
        RuleFor(c => c.SourceId).NotEmpty();
        RuleFor(c => c.Reason).MaximumLength(FiscalInvoiceRecord.NotNeededReasonMaxLength)
            .WithMessage($"The reason can be at most {FiscalInvoiceRecord.NotNeededReasonMaxLength} characters.");
    }
}

public class SetFiscalInvoiceNeededHandler(
    IAppDbContext db, ICurrentUser currentUser, TimeProvider clock, ILogger<SetFiscalInvoiceNeededHandler> logger)
    : IRequestHandler<SetFiscalInvoiceNeededCommand>
{
    public const string DefaultReason = "Marked not needed";

    public async Task Handle(SetFiscalInvoiceNeededCommand command, CancellationToken ct)
    {
        FiscalInvoiceSourceKind kind = Enum.Parse<FiscalInvoiceSourceKind>(command.Kind);
        InvoiceItemsLoader.SourceRef source = await FiscalInvoiceRules.FindAsync(db, kind, command.SourceId, ct);

        FiscalInvoiceRecord? record = await db.FiscalInvoiceRecords.FirstOrDefaultAsync(r => r.SourceId == command.SourceId, ct);
        if (record?.Nivf is not null)
            throw new ConflictException("This item is already issued.");

        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (record is null)
        {
            record = new FiscalInvoiceRecord { SourceKind = kind, SourceId = command.SourceId, StudioId = source.StudioId, CreatedAt = now };
            db.FiscalInvoiceRecords.Add(record);
        }

        record.NotNeeded = !command.Needed;
        record.NotNeededReason = command.Needed ? null : (string.IsNullOrWhiteSpace(command.Reason) ? DefaultReason : command.Reason.Trim());
        record.NeededChangedByUserId = currentUser.UserId;
        record.NeededChangedAt = now;
        record.UpdatedAt = now;
        await db.SaveChangesAsync(ct);

        command.AuditedStudioId = source.StudioId;
        logger.LogInformation("Fiscal invoice for {SourceKind} {SourceId}, studio {StudioId}: needed {Needed}",
            kind, command.SourceId, source.StudioId, command.Needed);
    }
}
