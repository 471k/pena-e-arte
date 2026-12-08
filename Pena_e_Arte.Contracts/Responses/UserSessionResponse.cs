namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// PB3: one signed-in device of the caller. Device and times only: no address, no place, nothing of the token.
/// </summary>
public record UserSessionResponse(
    Guid Id,
    string Device,
    DateTime SignedInAt,
    DateTime LastActiveAt,
    bool Current);

/// <summary>PB3: how many other devices were signed out.</summary>
public record RevokeOtherSessionsResponse(int SignedOut);
