namespace Pena_e_Arte.Contracts.Requests;

/// <param name="SizeBytes">The file's size in bytes. Required; the signed URL accepts exactly this many.</param>
public record PresignUploadRequest(string ObjectKey, string ContentType, long? SizeBytes);
