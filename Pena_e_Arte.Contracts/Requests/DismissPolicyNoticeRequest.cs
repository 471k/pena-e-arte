namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Key">The key of the notice that was on screen (<c>PolicyNoticeResponse.Key</c>).</param>
public record DismissPolicyNoticeRequest(string Key);
