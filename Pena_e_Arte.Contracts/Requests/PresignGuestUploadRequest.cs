namespace Pena_e_Arte.Contracts.Requests;

/// <summary>Category: "area" | "reference".</summary>
/// <param name="SizeBytes">The file's size in bytes. Required; the signed URL accepts exactly this many.</param>
public record PresignGuestUploadRequest(string ContentType, string Category, long? SizeBytes);
