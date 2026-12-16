using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Storage;

/// <summary>
/// Every object key a stored value might name. Shared by the orphaned-object sweep (StoredObjectReferenceReader) and,
/// since RUN13, by <see cref="PersonalFileDeletion"/>, so "is this file still named by a row?" has one answer.
/// </summary>
public static class StorageKeyCandidates
{
    /// <summary>
    /// Every key a stored value might name: the key behind a known address, the path after the host of
    /// any absolute http(s) URL, and the value itself when it is not a URL at all (a bare key).
    ///
    /// The path-after-host candidate is load-bearing, not just generous. TryParse refuses a value with a
    /// query or fragment, such as "https://media.tattooos.co/{studioId}/portfolio/x.jpg?v=2". The path candidate stops at '?' and '#'
    /// and yields "{studioId}/portfolio/x.jpg", which is what protects that object. Do not remove it.
    ///
    /// Not decoded (accepted residual risk, Desktop 18 Nov): a leading-slash relative path ("/{studioId}/...")
    /// or a protocol-relative URL ("//host/{studioId}/..."). Unreachable today, because nine of the eleven
    /// columns are validated as storage references and PortfolioImage holds either a presigned upload
    /// URL or an external link. CandidateKeys_DecodableShapes pins this; relaxing a validator must revisit it.
    /// </summary>
    public static IEnumerable<string> From(string value, IR2Service r2)
    {
        if (string.IsNullOrWhiteSpace(value)) yield break;
        string trimmed = value.Trim();

        // Public, older public or private (RUN10: https://private.invalid/{key}). The bucket is left out on purpose: a
        // row protects its key in BOTH buckets, so a copy made by the move to private storage is never an orphan.
        if (r2.TryParse(trimmed) is { } known) yield return known.Key;

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            // The raw text after "scheme://host[:port]/", up to any query or fragment: keys are stored
            // unescaped (R2Service.ToReference concatenates), so Uri.AbsolutePath's escaping is avoided.
            int hostStart = trimmed.IndexOf("://", StringComparison.Ordinal) + 3;
            int pathStart = trimmed.IndexOf('/', hostStart);
            if (pathStart >= 0)
            {
                string path = trimmed[(pathStart + 1)..];
                int end = path.IndexOfAny(['?', '#']);
                if (end >= 0) path = path[..end];
                if (path.Length > 0) yield return path;
            }
        }
        else
        {
            yield return trimmed;
        }
    }
}
