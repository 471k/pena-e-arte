using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Files;

/// <summary>
/// RUN10: the two questions that used to be one ("is this URL on our host?"). A row holds a reference; only some
/// references may be opened without a signature.
/// </summary>
public static class StorageReferenceRules
{
    /// <summary>Did our storage issue this value (public address, older public address, or the private form)?</summary>
    public static bool IsStorageReference(this IR2Service r2, string? value) => r2.TryParse(value) is not null;

    /// <summary>
    /// For anything a request sends to be stored: a reference to a file of THIS studio. Reading a row signs whatever
    /// it holds, so accepting any key would let a caller store another studio's key and be handed a link to it.
    /// </summary>
    public static bool IsStudioReference(this IR2Service r2, string? value, Guid studioId) =>
        r2.TryParse(value) is { } stored && StorageFolders.BelongsToStudio(stored.Key, studioId);

    /// <summary>May this value be opened as it is, without a signature? Public portfolio files only.</summary>
    public static bool IsPubliclyServable(this IR2Service r2, string? value) =>
        r2.TryParse(value) is { Bucket: StorageBucket.Public } stored && StorageFolders.IsPublic(stored.Key);

    /// <summary><see cref="IR2Service.GetReadUrl"/> for a list, in the same order.</summary>
    public static List<string> GetReadUrls(this IR2Service r2, IEnumerable<string> storedValues, TimeSpan? ttl = null) =>
        storedValues.Select(v => r2.GetReadUrl(v, ttl)).ToList();

    /// <summary><see cref="IR2Service.GetReadUrl"/>, or null when the row holds no file.</summary>
    public static string? GetReadUrlOrNull(this IR2Service r2, string? storedValue, TimeSpan? ttl = null) =>
        string.IsNullOrEmpty(storedValue) ? null : r2.GetReadUrl(storedValue, ttl);
}
