using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Platform.Storage;

/// <summary>The columns whose files can be private.</summary>
internal enum StoredFileColumn
{
    ConsentForm,
    IntakeForm,
    ConductReport,
    TattooRecord,
    AppointmentAttachment,
    BookingDraftAttachment,
    DesignRevision,
    FeedbackReport,
    ChatMessagePhoto,
    SupportScreenshot,
}

/// <summary>One stored value: the column and row it is in, and the value as stored.</summary>
internal sealed record StoredFileValue(StoredFileColumn Column, Guid RowId, string Value);

/// <summary>
/// Reads and rewrites every column that can name a private file, for the private-storage move (RUN10).
///
/// Cross-tenant and soft-deleted rows included (IgnoreQueryFilters usage #63): the move is platform-wide, the admin
/// has no tenant, and a soft-deleted row can be restored, so it must follow its file too. ConductReport,
/// FeedbackReport and SupportScreenshot have no query filter.
///
/// A new column that can hold a private file belongs here AND in StoredObjectReferenceReader.
/// </summary>
internal sealed class StoredFileRows(IAppDbContext db)
{
    public async Task<List<StoredFileValue>> ReadAsync(CancellationToken ct)
    {
        List<StoredFileValue> values = [];

        values.AddRange((await db.ConsentForms.IgnoreQueryFilters().Where(c => c.FileUrl != null)
                .Select(c => new { c.Id, c.FileUrl }).ToListAsync(ct))
            .Select(c => new StoredFileValue(StoredFileColumn.ConsentForm, c.Id, c.FileUrl!)));
        values.AddRange((await db.IntakeForms.IgnoreQueryFilters().Where(i => i.FileUrl != null)
                .Select(i => new { i.Id, i.FileUrl }).ToListAsync(ct))
            .Select(i => new StoredFileValue(StoredFileColumn.IntakeForm, i.Id, i.FileUrl!)));
        values.AddRange((await db.AppointmentAttachments.IgnoreQueryFilters()
                .Select(a => new { a.Id, a.ImageUrl }).ToListAsync(ct))
            .Select(a => new StoredFileValue(StoredFileColumn.AppointmentAttachment, a.Id, a.ImageUrl)));
        values.AddRange((await db.BookingDraftAttachments.IgnoreQueryFilters()
                .Select(a => new { a.Id, a.ImageUrl }).ToListAsync(ct))
            .Select(a => new StoredFileValue(StoredFileColumn.BookingDraftAttachment, a.Id, a.ImageUrl)));
        values.AddRange((await db.ChatMessagePhotos.IgnoreQueryFilters()
                .Select(p => new { p.Id, p.ImageUrl }).ToListAsync(ct))
            .Select(p => new StoredFileValue(StoredFileColumn.ChatMessagePhoto, p.Id, p.ImageUrl)));
        values.AddRange((await db.SupportScreenshots
                .Select(s => new { s.Id, s.ImageUrl }).ToListAsync(ct))
            .Select(s => new StoredFileValue(StoredFileColumn.SupportScreenshot, s.Id, s.ImageUrl)));
        values.AddRange((await db.DesignRevisions.IgnoreQueryFilters()
                .Select(d => new { d.Id, d.FileUrl }).ToListAsync(ct))
            .Select(d => new StoredFileValue(StoredFileColumn.DesignRevision, d.Id, d.FileUrl)));
        values.AddRange((await db.TattooRecords.IgnoreQueryFilters()
                .Select(t => new { t.Id, t.PhotoUrls }).ToListAsync(ct))
            .SelectMany(t => t.PhotoUrls.Select(u => new StoredFileValue(StoredFileColumn.TattooRecord, t.Id, u))));
        values.AddRange((await db.ConductReports
                .Select(r => new { r.Id, r.AttachmentUrls }).ToListAsync(ct))
            .SelectMany(r => r.AttachmentUrls.Select(u => new StoredFileValue(StoredFileColumn.ConductReport, r.Id, u))));
        values.AddRange((await db.FeedbackReports
                .Select(r => new { r.Id, r.AttachmentUrls }).ToListAsync(ct))
            .SelectMany(r => r.AttachmentUrls.Select(u => new StoredFileValue(StoredFileColumn.FeedbackReport, r.Id, u))));

        return values;
    }

    /// <summary>Values a page shows to everyone (portfolios, profiles, studio covers): a file they name stays public.</summary>
    public async Task<List<string>> ReadPublicPageValuesAsync(CancellationToken ct)
    {
        List<string> values = await db.PortfolioImages.IgnoreQueryFilters().Select(p => p.ImageUrl).ToListAsync(ct);
        values.AddRange((await db.Artists.IgnoreQueryFilters().Where(a => a.ProfileImageUrl != null)
            .Select(a => a.ProfileImageUrl).ToListAsync(ct))!);
        values.AddRange((await db.Artists.IgnoreQueryFilters().Where(a => a.AvatarUrl != null)
            .Select(a => a.AvatarUrl).ToListAsync(ct))!);
        values.AddRange((await db.Studios.Where(s => s.CoverImageUrl != null).Select(s => s.CoverImageUrl).ToListAsync(ct))!);
        values.AddRange((await db.Studios.Where(s => s.LogoUrl != null).Select(s => s.LogoUrl).ToListAsync(ct))!);
        return values;
    }

    /// <summary>
    /// Puts the new reference in one row, without saving. Loaded fresh, and changed only where the old value still
    /// stands, so an edit made since the read is never overwritten.
    /// </summary>
    public async Task ReplaceAsync(StoredFileValue stored, string reference, CancellationToken ct)
    {
        switch (stored.Column)
        {
            case StoredFileColumn.ConsentForm:
                ConsentForm? consent = await db.ConsentForms.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == stored.RowId, ct);
                if (consent?.FileUrl == stored.Value) consent.FileUrl = reference;
                break;
            case StoredFileColumn.IntakeForm:
                IntakeForm? intake = await db.IntakeForms.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == stored.RowId, ct);
                if (intake?.FileUrl == stored.Value) intake.FileUrl = reference;
                break;
            case StoredFileColumn.AppointmentAttachment:
                AppointmentAttachment? photo = await db.AppointmentAttachments.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.Id == stored.RowId, ct);
                if (photo?.ImageUrl == stored.Value) photo.ImageUrl = reference;
                break;
            case StoredFileColumn.BookingDraftAttachment:
                BookingDraftAttachment? draftPhoto = await db.BookingDraftAttachments.IgnoreQueryFilters()
                    .FirstOrDefaultAsync(a => a.Id == stored.RowId, ct);
                if (draftPhoto?.ImageUrl == stored.Value) draftPhoto.ImageUrl = reference;
                break;
            case StoredFileColumn.ChatMessagePhoto:
                ChatMessagePhoto? messagePhoto = await db.ChatMessagePhotos.IgnoreQueryFilters().FirstOrDefaultAsync(p => p.Id == stored.RowId, ct);
                if (messagePhoto?.ImageUrl == stored.Value) messagePhoto.ImageUrl = reference;
                break;
            case StoredFileColumn.SupportScreenshot:
                SupportScreenshot? screenshot = await db.SupportScreenshots.FirstOrDefaultAsync(s => s.Id == stored.RowId, ct);
                if (screenshot?.ImageUrl == stored.Value) screenshot.ReplaceImage(reference);
                break;
            case StoredFileColumn.DesignRevision:
                DesignRevision? revision = await db.DesignRevisions.IgnoreQueryFilters().FirstOrDefaultAsync(d => d.Id == stored.RowId, ct);
                if (revision?.FileUrl == stored.Value) revision.FileUrl = reference;
                break;
            case StoredFileColumn.TattooRecord:
                TattooRecord? record = await db.TattooRecords.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == stored.RowId, ct);
                if (record is not null)
                    record.PhotoUrls = record.PhotoUrls.Select(u => u == stored.Value ? reference : u).ToList();
                break;
            case StoredFileColumn.ConductReport:
                ConductReport? conduct = await db.ConductReports.FirstOrDefaultAsync(r => r.Id == stored.RowId, ct);
                conduct?.ReplaceAttachment(stored.Value, reference);
                break;
            case StoredFileColumn.FeedbackReport:
                FeedbackReport? feedback = await db.FeedbackReports.FirstOrDefaultAsync(r => r.Id == stored.RowId, ct);
                feedback?.ReplaceAttachment(stored.Value, reference);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(stored), stored.Column, "No such column.");
        }
    }
}
