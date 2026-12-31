namespace Pena_e_Arte.Contracts.Responses;

/// <summary>What the next request to /auth/second-step needs. The ticket is no session: it only opens the question.</summary>
public record SecondStepResponse(string Ticket, int ExpiresInSeconds);

/// <summary>
/// The answer to a sign-in: exactly one of the two is set. On the wire it is either <see cref="AuthResponse"/> itself, as
/// it always was, or <see cref="SecondStepRequiredResponse"/>. So a tab that is still open from before finds no tokens and
/// shows its ordinary error.
/// </summary>
public record SignInResponse(AuthResponse? Tokens, SecondStepResponse? SecondStep);

public record SecondStepRequiredResponse(SecondStepResponse SecondStep);

/// <summary>
/// <paramref name="IsOffered"/>: this account can switch it on. <paramref name="CanTurnOff"/> is false for a platform
/// admin. <paramref name="HasPassword"/> tells the page what to ask for first. <paramref name="IsRequired"/>: this account
/// can't work without it, so the page says so while it is off.
/// </summary>
public record TwoStepStatusResponse(
    bool IsOffered, bool On, DateTime? Since, int RecoveryCodesLeft, bool CanTurnOff, bool HasPassword,
    bool IsRequired = false);

/// <summary>The key as an image to scan (a PNG as a data address) and as text to type in. Never stored by the page.</summary>
public record TwoStepSetupResponse(string QrCode, string Key);

/// <summary>The only time the codes can be read.</summary>
public record RecoveryCodesResponse(IReadOnlyList<string> Codes);
