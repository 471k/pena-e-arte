using FluentValidation;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Storage;

public enum StorageMoveMode
{
    /// <summary>Counts what a move would do. Writes nothing.</summary>
    DryRun,

    /// <summary>Public to private, then deletes the public copies.</summary>
    Move,

    /// <summary>Private back to public, for rolling the app back past RUN10. Deletes nothing.</summary>
    Reverse,
}

/// <summary>
/// RUN10: moves the files uploaded before private storage existed. In order:
/// 1. copy each public file to the same key in the private bucket, and compare size and SHA-256 of both;
/// 2. point every row that names the file at the private copy, in one save;
/// 3. only when every file of the step is through 1 and 2, delete the public copies.
///
/// The step is decided by the FILE (its folder), not by the table: a booked catalogue design is one file named by both
/// a design and an appointment, and moving it for one of them would break the other.
///
/// Safe to run again at any point. Nothing is remembered between runs: each phase works out what is left from the rows
/// and the buckets, and deletes a public file only if no row names the public copy any more.
///
/// Files no row names are counted, never moved or deleted. Logs and the response hold counts only.
/// </summary>
public record MoveFilesToPrivateStorageCommand(MoveFilesToPrivateStorageRequest Request)
    : IRequest<StorageMoveResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.FilesMovedToPrivateStorage;
    public string AuditTargetType => AuditTargetTypes.Platform;
    public Guid AuditTargetId => Guid.Empty; // platform-wide, no single target
    public bool ShouldAudit => Request.Mode != nameof(StorageMoveMode.DryRun);

    // Set by the handler before it returns; read back by AuditLogBehavior for the metadata.
    public StorageMoveResponse? Result { get; set; }
}

public class MoveFilesToPrivateStorageValidator : AbstractValidator<MoveFilesToPrivateStorageCommand>
{
    public MoveFilesToPrivateStorageValidator()
    {
        RuleFor(c => c.Request.Step).InclusiveBetween(1, 2).WithMessage("Step must be 1 or 2.");
        RuleFor(c => c.Request.Mode).Must(m => Enum.GetNames<StorageMoveMode>().Contains(m))
            .WithMessage("Mode must be DryRun, Move or Reverse.");
    }
}

public class MoveFilesToPrivateStorageHandler(
    IAppDbContext db, IR2Service r2, ILogger<MoveFilesToPrivateStorageHandler> logger)
    : IRequestHandler<MoveFilesToPrivateStorageCommand, StorageMoveResponse>
{
    /// <summary>Written by a job and found by listing: the one kind no row names.</summary>
    private const string ReportsFolder = "reports";

    private static readonly string[] StepTwoFolders = ["designs", "feedback", ReportsFolder];

    public async Task<StorageMoveResponse> Handle(MoveFilesToPrivateStorageCommand command, CancellationToken ct)
    {
        int step = command.Request.Step;
        StorageMoveMode mode = Enum.Parse<StorageMoveMode>(command.Request.Mode);
        StorageBucket from = mode == StorageMoveMode.Reverse ? StorageBucket.Private : StorageBucket.Public;
        StorageBucket to = mode == StorageMoveMode.Reverse ? StorageBucket.Public : StorageBucket.Private;
        StoredFileRows rows = new(db);

        HashSet<string> shownPublicly = KeysOf(await rows.ReadPublicPageValuesAsync(ct));
        ILookup<string, StoredFileValue> named = await NamedIn(rows, from, step, ct);
        List<string> reports = step == 2 ? await ReportKeysAsync(from, ct) : [];
        List<string> keys = named.Select(g => g.Key).Union(reports).Where(k => !shownPublicly.Contains(k))
            .Order(StringComparer.Ordinal).ToList();

        Tally tally = new() { KeptPublic = named.Count(g => shownPublicly.Contains(g.Key)) };
        tally.Orphans = await CountOrphansAsync(step, rows, shownPublicly, ct);
        HashSet<string> verified = new(StringComparer.Ordinal);

        foreach (string key in keys)
        {
            if (mode == StorageMoveMode.DryRun) await CountAsync(key, named[key].Count(), tally, ct);
            else await CopyAndRewriteAsync(key, named[key].ToList(), from, to, rows, verified, tally, ct);
            if (tally.StoppedBecause is not null) break;
        }

        if (mode == StorageMoveMode.Move && tally.StoppedBecause is null)
            await DeletePublicCopiesAsync(step, rows, shownPublicly, verified, tally, ct);

        StorageMoveResponse result = new(
            step, mode.ToString(), keys.Sum(k => named[k].Count()), keys.Count, tally.Copied, tally.AlreadyCopied,
            tally.Missing, tally.KeptPublic, tally.RowsUpdated, tally.PublicCopiesDeleted, tally.Orphans, tally.Bytes,
            tally.StoppedBecause,
            keys.GroupBy(StorageFolders.KindFolder).OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new StorageMoveKindResponse(g.Key, g.Sum(k => named[k].Count()), g.Count())).ToList());
        command.Result = result;
        Log(result);
        return result;
    }

    private async Task CountAsync(string key, int rowCount, Tally tally, CancellationToken ct)
    {
        R2ObjectStat? inPublic = await r2.HeadAsync(StorageBucket.Public, key, ct);
        R2ObjectStat? inPrivate = await r2.HeadAsync(StorageBucket.Private, key, ct);
        if (inPublic is null && inPrivate is null) { tally.Missing++; return; }

        if (inPrivate is not null)
        {
            tally.AlreadyCopied++;
            if (inPublic is not null && inPublic.SizeBytes != inPrivate.SizeBytes) tally.StoppedBecause = Mismatch(key, null);
        }
        else
        {
            tally.Copied++;
            tally.Bytes += inPublic!.SizeBytes;
        }
        if (inPublic is not null) tally.PublicCopiesDeleted++;
        tally.RowsUpdated += rowCount;
    }

    private async Task CopyAndRewriteAsync(
        string key, List<StoredFileValue> named, StorageBucket from, StorageBucket to, StoredFileRows rows,
        HashSet<string> verified, Tally tally, CancellationToken ct)
    {
        R2ObjectChecksum? source = await r2.GetChecksumAsync(from, key, ct);
        R2ObjectChecksum? copy = await r2.GetChecksumAsync(to, key, ct);
        if (source is null && copy is null) { tally.Missing++; return; }

        if (copy is not null) tally.AlreadyCopied++;
        else
        {
            await r2.CopyBetweenBucketsAsync(key, from, to, ct);
            copy = await r2.GetChecksumAsync(to, key, ct);
            tally.Copied++;
            tally.Bytes += source!.SizeBytes;
        }

        // No source: an earlier run already deleted it after this same check, and a row was saved with the old address
        // since (a form left open). Only the row needs fixing.
        if (source is not null && copy != source)
        {
            tally.StoppedBecause = Mismatch(key, named.FirstOrDefault());
            return;
        }
        verified.Add(key);

        string reference = r2.ToReference(to, key);
        foreach (StoredFileValue value in named) await rows.ReplaceAsync(value, reference, ct);
        await db.SaveChangesAsync(ct);
        tally.RowsUpdated += named.Count;
    }

    /// <summary>Works from what the rows say NOW, so it also finishes a run that stopped between the rewrite and here.</summary>
    private async Task DeletePublicCopiesAsync(
        int step, StoredFileRows rows, HashSet<string> shownPublicly, HashSet<string> verified, Tally tally, CancellationToken ct)
    {
        ILookup<string, StoredFileValue> stillPublic = await NamedIn(rows, StorageBucket.Public, step, ct);
        ILookup<string, StoredFileValue> movedNow = await NamedIn(rows, StorageBucket.Private, step, ct);
        IEnumerable<string> reports = step == 2 ? await ReportKeysAsync(StorageBucket.Private, ct) : [];

        foreach (string key in movedNow.Select(g => g.Key).Union(reports).Order(StringComparer.Ordinal))
        {
            if (stillPublic.Contains(key) || shownPublicly.Contains(key)) continue;
            if (await r2.HeadAsync(StorageBucket.Public, key, ct) is null) continue;
            if (!verified.Contains(key))
            {
                R2ObjectChecksum? inPublic = await r2.GetChecksumAsync(StorageBucket.Public, key, ct);
                R2ObjectChecksum? inPrivate = await r2.GetChecksumAsync(StorageBucket.Private, key, ct);
                if (inPrivate is null || inPrivate != inPublic)
                {
                    tally.StoppedBecause = Mismatch(key, movedNow[key].FirstOrDefault());
                    return;
                }
            }
            await r2.DeleteAsync(StorageBucket.Public, key, ct);
            tally.PublicCopiesDeleted++;
        }
    }

    /// <summary>The stored values that name a file of this step in this bucket, by key.</summary>
    private async Task<ILookup<string, StoredFileValue>> NamedIn(
        StoredFileRows rows, StorageBucket bucket, int step, CancellationToken ct) =>
        (await rows.ReadAsync(ct))
            .Select(v => (Value: v, Stored: r2.TryParse(v.Value)))
            .Where(v => v.Stored is { } stored && stored.Bucket == bucket && IsInStep(stored.Key, step))
            .ToLookup(v => v.Stored!.Value.Key, v => v.Value, StringComparer.Ordinal);

    private async Task<List<string>> ReportKeysAsync(StorageBucket bucket, CancellationToken ct) =>
        (await r2.ListByPrefixAsync(bucket, $"{ReportsFolder}/", ct)).Select(o => o.Key).ToList();

    private async Task<int> CountOrphansAsync(
        int step, StoredFileRows rows, HashSet<string> shownPublicly, CancellationToken ct)
    {
        HashSet<string> known = KeysOf((await rows.ReadAsync(ct)).Select(v => v.Value));
        return (await r2.ListAllExceptAsync(StorageBucket.Public, ["_quarantine/"], ct))
            .Count(o => IsInStep(o.Key, step) && StorageFolders.KindFolder(o.Key) != ReportsFolder
                && !known.Contains(o.Key) && !shownPublicly.Contains(o.Key));
    }

    private HashSet<string> KeysOf(IEnumerable<string> values) =>
        values.Select(v => r2.TryParse(v)).OfType<StorageObjectRef>().Select(r => r.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Step 1 is everything that isn't portfolio or step 2, so an old file in an unknown folder moves too.</summary>
    private static bool IsInStep(string key, int step) =>
        !StorageFolders.IsPublic(key) && StepTwoFolders.Contains(StorageFolders.KindFolder(key)) == (step == 2);

    /// <summary>Names the kind and the row, never the key.</summary>
    private static string Mismatch(string key, StoredFileValue? row) =>
        $"A copy doesn't match its original (kind {StorageFolders.KindFolder(key)}"
        + (row is null ? ")" : $", {row.Column} {row.RowId})") + ". Nothing was deleted after it.";

    private void Log(StorageMoveResponse r)
    {
        logger.Log(
            r.StoppedBecause is null ? LogLevel.Information : LogLevel.Error,
            "Private storage step {Step} ({Mode}): {Files} file(s) named by {Rows} stored value(s); {Copied} copied "
            + "({Bytes} bytes), {AlreadyCopied} already copied, {Missing} missing, {KeptPublic} kept public, "
            + "{RowsUpdated} stored value(s) rewritten, {PublicCopiesDeleted} public copies deleted, {Orphans} unnamed "
            + "file(s) left alone; stopped because: {StoppedBecause}",
            r.Step, r.Mode, r.Files, r.Rows, r.Copied, r.Bytes, r.AlreadyCopied, r.Missing, r.KeptPublic, r.RowsUpdated,
            r.PublicCopiesDeleted, r.Orphans, r.StoppedBecause ?? "it didn't");
    }

    private sealed class Tally
    {
        public int Copied { get; set; }
        public int AlreadyCopied { get; set; }
        public int Missing { get; set; }
        public int KeptPublic { get; init; }
        public int RowsUpdated { get; set; }
        public int PublicCopiesDeleted { get; set; }
        public int Orphans { get; set; }
        public long Bytes { get; set; }
        public string? StoppedBecause { get; set; }
    }
}
