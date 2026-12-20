namespace Pena_e_Arte.Contracts.Requests;

/// <summary>
/// Studio sign-up in one request: the studio (as RegisterStudioRequest; its OwnerEmail is the account's email) and
/// exactly one way to sign in: a password, or an OAuth provider ("google" or "apple") with its ID token.
/// </summary>
public record RegisterStudioOwnerRequest(
    RegisterStudioRequest Studio,
    string? Password = null,
    string? OAuthProvider = null,
    string? OAuthIdToken = null);
