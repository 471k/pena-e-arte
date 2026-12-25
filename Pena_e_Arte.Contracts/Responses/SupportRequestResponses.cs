namespace Pena_e_Arte.Contracts.Responses;

/// <param name="Reference">What the request is called, for example "SR-1A2B3C4D".</param>
/// <param name="RoutedTo">Who got it: "StudioOwner" or "PlatformAdmin". Can differ from what the person picked.</param>
public record SupportRequestSentResponse(Guid Id, string Reference, string RoutedTo);

/// <param name="Count">How many of the caller's requests have an answer they haven't opened.</param>
public record NewSupportAnswersResponse(int Count);
