namespace Pena_e_Arte.Application.Files;

/// <summary>
/// RUN10: which files are public. The signed-in presign route takes its folder from the browser, so the folder
/// decides the bucket; an allowlist means a new or misspelled folder goes PRIVATE, and a feature that forgets this
/// file breaks visibly instead of leaking.
/// </summary>
public static class StorageFolders
{
    /// <summary>The only public folder, always directly under a studio: {studioId}/portfolio/...</summary>
    public const string Portfolio = "portfolio";

    /// <summary>Where a visitor without an account uploads booking photos: {this}{studioId}/{category}/...</summary>
    public const string GuestPendingPrefix = "appointments/guest-pending/";

    /// <summary>True for {studioId}/portfolio/{...}, and nothing else.</summary>
    public static bool IsPublic(string objectKey) =>
        TrySplitStudioKey(objectKey, out string? folder) && folder == Portfolio;

    /// <summary>
    /// The folder that names a key's kind of file: the one under the studio id, or the first one when the key is not
    /// under a studio. Empty when the key has no folder.
    /// </summary>
    public static string KindFolder(string objectKey)
    {
        if (TrySplitStudioKey(objectKey, out string? folder)) return folder ?? string.Empty;
        int slash = objectKey.IndexOf('/');
        return slash <= 0 ? string.Empty : objectKey[..slash];
    }

    /// <summary>Under the studio's own folder, or among its guests' uploads. Consent PDFs and reports are not: no
    /// request ever names one, only the server does.</summary>
    public static bool BelongsToStudio(string objectKey, Guid studioId) =>
        objectKey.StartsWith($"{studioId}/", StringComparison.Ordinal)
        || objectKey.StartsWith($"{GuestPendingPrefix}{studioId}/", StringComparison.Ordinal);

    private static bool TrySplitStudioKey(string objectKey, out string? folder)
    {
        folder = null;
        string[] parts = objectKey.Split('/');
        if (parts.Length < 2 || !Guid.TryParseExact(parts[0], "D", out _)) return false;
        folder = parts.Length >= 3 ? parts[1] : null;
        return true;
    }
}
