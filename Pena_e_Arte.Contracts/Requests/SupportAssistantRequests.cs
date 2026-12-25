namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Text">1 to 2,000 characters.</param>
/// <param name="Route">The page the person is on as a pattern ("/clients/:id"), never the real address.</param>
/// <param name="ScreenshotId">A picture that goes with it, uploaded before (screenshots/presign).</param>
public record SendSupportMessageRequest(string Text, string? Route, Guid? ScreenshotId = null);

/// <param name="ContentType">image/jpeg, image/png or image/webp.</param>
public record PresignSupportScreenshotRequest(string ContentType, long? SizeBytes);

public record RateSupportMessageRequest(bool Helpful);
