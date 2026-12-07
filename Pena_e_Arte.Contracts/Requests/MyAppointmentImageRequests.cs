namespace Pena_e_Arte.Contracts.Requests;

/// <summary>
/// PB1: asks for an upload URL for one reference image on the caller's own appointment. Only the content type comes
/// from the client; where the file is stored is decided by the server.
/// </summary>
public record PresignMyAppointmentImageRequest(string ContentType, long? SizeBytes);

/// <summary>PB1: the uploaded images to attach, by the public URLs the presign call returned.</summary>
public record AddMyAppointmentImagesRequest(IReadOnlyList<string> Urls);
