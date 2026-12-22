namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Url">What the upload-url answer named, after the upload.</param>
public record ChatMessagePhotoRequest(string Url, int Width, int Height);

/// <summary>Asks for an address to upload one photo to. The server names the file.</summary>
public record PresignMessagePhotoRequest(string ContentType, long? SizeBytes = null);
