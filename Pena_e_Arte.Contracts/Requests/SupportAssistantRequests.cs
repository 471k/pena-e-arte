namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Text">1 to 2,000 characters.</param>
/// <param name="Route">The page the person is on as a pattern ("/clients/:id"), never the real address.</param>
public record SendSupportMessageRequest(string Text, string? Route);

public record RateSupportMessageRequest(bool Helpful);
