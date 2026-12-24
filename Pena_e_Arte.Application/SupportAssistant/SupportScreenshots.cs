using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>A picture for the model: its real kind and its bytes.</summary>
public sealed record SupportPicture(string MediaType, byte[] Bytes);

/// <summary>
/// The one way to a picture from the Help window. By its owner, while it lives and only once for each use; anything else
/// isn't found. The browser says it covered and redrew the picture, but the server can't know that, so it looks at the file
/// itself before anyone uses it: is it really a picture, and not too large? One that fails is deleted.
/// </summary>
public sealed class SupportScreenshots(
    IAppDbContext db, IR2Service r2, ISupportSettings settings, TimeProvider clock, ILogger<SupportScreenshots> logger)
{
    /// <summary>Top-level and private (StorageFolders): no studio owns these, so none pays for their room.</summary>
    public const string Folder = "support-screenshots";

    public const int MaxPerRequest = 3;
    public const int MaxSide = 4000;

    /// <summary>What the model gets at most. The provider takes 10 MB as base64; ours are far smaller after redrawing.</summary>
    public const int MaxBytesForModel = 5 * 1024 * 1024;

    public const string NotAPicture = "We couldn't read this picture. Try a JPEG, PNG or WebP.";
    public static readonly string TooManyPixels = $"This picture is too large. It can be up to {MaxSide:N0} pixels wide and high.";
    public const string NeverArrived = "The picture didn't arrive. Add it again.";

    public static readonly IReadOnlyDictionary<string, string> ExtensionsByContentType = new Dictionary<string, string>
    {
        ["image/jpeg"] = "jpg",
        ["image/png"] = "png",
        ["image/webp"] = "webp",
    };

    /// <summary>404 while pictures are off, before anything else is looked at.</summary>
    public void RequireSwitchedOn(bool isGuest)
    {
        if (!settings.ScreenshotsEnabled || (isGuest && !settings.GuestEnabled)) throw new NotFoundException(nameof(SupportScreenshot), "off");
    }

    /// <summary>The caller's picture for a chat message, or 404.</summary>
    public async Task<SupportScreenshot> FindForChatAsync(Guid id, SupportCaller caller, CancellationToken ct) =>
        await FindAsync(id, caller, s => s.UsedInChatAt is null && s.SentToPersonAt is null, ct);

    /// <summary>Looks at the picture and hands it over for the model; without bytes when it is too heavy for that. The bytes that
    /// were looked at are the ones the model gets, so a file that is swapped in between changes nothing.</summary>
    public async Task<SupportPicture> OpenAsync(SupportScreenshot screenshot, CancellationToken ct)
    {
        StorageObjectRef file = FileOf(screenshot.ImageUrl);
        (PictureHeader? header, byte[] bytes, string? refusal) = await LookAsync(file, MaxBytesForModel, ct);
        if (refusal is not null || header is null) throw await RefuseAsync(screenshot, file, refusal ?? NotAPicture, ct);
        return new SupportPicture(header.MediaType, bytes);
    }

    /// <summary>
    /// Copies the caller's pictures to a request's own files and returns their references. The copy is made first and looked at
    /// after: the address the browser uploaded to still works for some minutes, but it never leads to the copy. The rows are
    /// marked and saved together with the request.
    /// </summary>
    public async Task<List<string>> CopyToRequestAsync(IReadOnlyList<Guid> ids, SupportCaller caller, CancellationToken ct)
    {
        List<string> copies = [];
        if (ids.Count == 0) return copies;
        RequireSwitchedOn(caller.IsGuest);

        // All of them first, so one that isn't found leaves no copies of the others.
        List<SupportScreenshot> screenshots = [];
        foreach (Guid id in ids.Distinct()) screenshots.Add(await FindAsync(id, caller, s => s.SentToPersonAt is null, ct));

        try
        {
            foreach (SupportScreenshot screenshot in screenshots)
            {
                StorageObjectRef file = FileOf(screenshot.ImageUrl);
                if (await r2.HeadAsync(file.Bucket, file.Key, ct) is null) throw await RefuseAsync(screenshot, file, NeverArrived, ct);

                string copyKey = $"feedback/{Guid.NewGuid():N}{Path.GetExtension(file.Key)}";
                await r2.CopyAsync(file.Bucket, file.Key, copyKey, ct);
                copies.Add(r2.ToReference(file.Bucket, copyKey));
                (_, _, string? refusal) = await LookAsync(new StorageObjectRef(file.Bucket, copyKey), PictureHeader.BytesNeeded, ct);
                if (refusal is not null) throw await RefuseAsync(screenshot, file, refusal, ct);
            }
        }
        catch
        {
            await DeleteCopiesAsync(copies);
            throw;
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        foreach (SupportScreenshot screenshot in screenshots) screenshot.SendToPerson(now);
        return copies;
    }

    /// <summary>For a request that could not be saved. What can't be deleted now is found by the orphaned-object sweep.</summary>
    public async Task DeleteCopiesAsync(IEnumerable<string> copies)
    {
        foreach (string copy in copies)
        {
            StorageObjectRef file = FileOf(copy);
            try { await r2.DeleteAsync(file.Bucket, file.Key, CancellationToken.None); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The kind of error only: its text can quote the key.
                logger.LogWarning("A picture's copy for a request that wasn't saved could not be deleted: {ErrorType}", ex.GetType().Name);
            }
        }
    }

    /// <summary>
    /// For the cleanup job, erasure and retention: deletes the files and takes out the rows, without saving. A row whose file
    /// couldn't be deleted stays, and the cleanup job tries again once it is old enough. No other row names these files.
    /// </summary>
    public static async Task<FileDeletionCounts> RemoveAsync(
        IAppDbContext db, IR2Service r2, IEnumerable<SupportScreenshot> screenshots, CancellationToken ct)
    {
        FileDeletionCounts files = new();
        foreach (SupportScreenshot screenshot in screenshots)
        {
            if (await PersonalFileDeletion.TryDeleteAsync(r2, [screenshot.ImageUrl], NoKeys, files, ct))
                db.SupportScreenshots.Remove(screenshot);
        }
        return files;
    }

    private static readonly HashSet<string> NoKeys = [];

    /// <summary>The first bytes, at most <paramref name="upTo"/>, and what is wrong with the file, if anything.</summary>
    private async Task<(PictureHeader? Header, byte[] Bytes, string? Refusal)> LookAsync(StorageObjectRef file, int upTo, CancellationToken ct)
    {
        R2ObjectStat? stat = await r2.HeadAsync(file.Bucket, file.Key, ct);
        if (stat is null) return (null, [], NeverArrived);
        if (stat.SizeBytes > UploadLimits.MaxFileBytes) return (null, [], UploadLimits.TooLargeMessage);
        if (stat.SizeBytes == 0) return (null, [], NotAPicture);

        // Half a picture is worth nothing to the model, so one that is too heavy for it is only looked at.
        bool isWhole = stat.SizeBytes <= upTo;
        byte[] bytes = await r2.ReadStartAsync(file.Bucket, file.Key, isWhole ? upTo : PictureHeader.BytesNeeded, ct) ?? [];
        PictureHeader? header = PictureHeader.Read(bytes);
        if (header is null) return (null, [], NotAPicture);
        return header.Width > MaxSide || header.Height > MaxSide ? (header, [], TooManyPixels) : (header, isWhole ? bytes : [], null);
    }

    /// <summary>Deletes what can't be used, with its row, and says why (422).</summary>
    private async Task<BusinessRuleViolationException> RefuseAsync(
        SupportScreenshot screenshot, StorageObjectRef file, string why, CancellationToken ct)
    {
        await r2.DeleteAsync(file.Bucket, file.Key, ct);
        db.SupportScreenshots.Remove(screenshot);
        await db.SaveChangesAsync(ct);
        return new BusinessRuleViolationException(why);
    }

    private async Task<SupportScreenshot> FindAsync(Guid id, SupportCaller caller, Func<SupportScreenshot, bool> isUnused, CancellationToken ct)
    {
        RequireSwitchedOn(caller.IsGuest);
        SupportScreenshot? screenshot = await db.SupportScreenshots.Of(caller, clock.GetUtcNow().UtcDateTime).FirstOrDefaultAsync(s => s.Id == id, ct);
        return screenshot is not null && isUnused(screenshot) ? screenshot : throw new NotFoundException(nameof(SupportScreenshot), id);
    }

    private StorageObjectRef FileOf(string reference) =>
        r2.TryParse(reference) ?? throw new NotFoundException(nameof(SupportScreenshot), "file");
}
