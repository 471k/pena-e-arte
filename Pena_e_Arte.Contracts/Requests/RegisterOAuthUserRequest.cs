namespace Pena_e_Arte.Contracts.Requests;

/// <summary>
/// A client signing up with Google or Apple. <c>StudioId</c> is optional, as on <see cref="RegisterUserRequest"/>: without
/// one the account has no studio until its first booking. Studio owners sign up at <c>/auth/register/studio-owner</c>.
/// </summary>
public record RegisterOAuthUserRequest(
    string Provider,
    string IdToken,
    string Role,
    Guid? StudioId = null);
