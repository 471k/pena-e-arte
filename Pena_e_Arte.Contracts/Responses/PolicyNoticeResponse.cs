namespace Pena_e_Arte.Contracts.Responses;

/// <summary>What the signed-in person still has to be told: a legal text changes on <paramref name="EffectiveDate"/>.</summary>
public record PolicyNoticeResponse(string Key, DateOnly EffectiveDate, string Message);
