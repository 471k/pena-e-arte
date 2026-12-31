namespace Pena_e_Arte.Contracts.Requests;

/// <summary>The second step of signing in: a code from the authenticator app, or a recovery code.</summary>
public record SecondStepRequest(string Ticket, string Code, bool IsRecoveryCode = false);

/// <summary>
/// Shows that the signed-in person is still the one who signed in: the password, or, for an account without one, a new
/// sign-in with Google or Apple (<paramref name="Provider"/> is "google" or "apple").
/// </summary>
public record IdentityProof(string? Password = null, string? Provider = null, string? IdToken = null);

/// <summary>Asks for a key to scan. <paramref name="Code"/> is only needed when two-step sign-in is on already, to move it
/// to another phone.</summary>
public record BeginTwoStepRequest(IdentityProof Proof, string? Code = null, bool IsRecoveryCode = false);

public record ConfirmTwoStepRequest(string Code);

/// <summary>For switching it off and for new recovery codes: both ask for the proof and a code.</summary>
public record ChangeTwoStepRequest(IdentityProof Proof, string Code, bool IsRecoveryCode = false);
