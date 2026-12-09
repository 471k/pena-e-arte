using FluentValidation;

namespace Pena_e_Arte.Application.Files;

/// <summary>
/// The one size limit for a file a person uploads, on every upload path: reference and placement images (signed in
/// and guest), design files, portfolio and profile images, consent and intake attachments, report and feedback
/// attachments.
/// <para>Uploads go from the browser straight to object storage through a signed URL, so the API never sees the
/// bytes. The caller therefore states the file's size when it asks for the URL; every presign validator checks it
/// with <see cref="MustBeAnAllowedFileSize{T}"/>, and the storage service signs that exact size into the URL
/// (<c>CloudflareR2:BindUploadSize</c>), so storage refuses a body of any other length.</para>
/// <para>A request that states no size: refused where the switch is on (the URL could not be held to a size);
/// let through where it is off, so a browser tab still running the app from before this change keeps uploading
/// until it is reloaded. The app itself always states the size.</para>
/// <para>25 MB was chosen on 7 Dec 2026: no limit existed anywhere before, on the client or on the server. It is
/// well above a phone photo (3 to 12 MB) or a scanned PDF, and far below what would let one upload eat a studio's
/// storage allowance.</para>
/// </summary>
public static class UploadLimits
{
    public const int MaxFileMegabytes = 25;

    /// <summary>25 MB in bytes (25 x 1024 x 1024 = 26,214,400).</summary>
    public const long MaxFileBytes = MaxFileMegabytes * 1024L * 1024L;

    public static readonly string TooLargeMessage =
        $"This file is too large. Files can be up to {MaxFileMegabytes} MB.";

    public const string SizeInvalidMessage = "SizeBytes must be the size of the file in bytes, above zero.";

    /// <summary>What a person sees when the size is required (<c>CloudflareR2:BindUploadSize</c> on) and their tab
    /// did not send one: only a tab running the app from before the size was sent can get here. The storage
    /// service throws it as a <c>ClientReloadRequiredException</c>, so the answer also carries the code
    /// CLIENT_RELOAD_REQUIRED and a newer app shows its "TattooOS has been updated" bar (REL1).</summary>
    public const string SizeRequiredMessage = "Please reload this page, then choose the file again.";

    /// <summary>When stated: above zero and at most <see cref="MaxFileBytes"/>. One message per failure, never two.
    /// A missing size passes here; the storage service refuses it where sizes are signed into the URL.</summary>
    public static IRuleBuilderOptions<T, long?> MustBeAnAllowedFileSize<T>(this IRuleBuilder<T, long?> rule) =>
        rule
            .Must(size => size is null or > 0).WithMessage(SizeInvalidMessage)
            .Must(size => size is null or <= 0 or <= MaxFileBytes).WithMessage(TooLargeMessage);
}
