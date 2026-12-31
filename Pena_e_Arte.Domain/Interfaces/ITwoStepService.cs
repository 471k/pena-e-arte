namespace Pena_e_Arte.Domain.Interfaces;

/// <summary><c>Since</c> is null while it is off. <c>RecoveryCodesLeft</c> counts the unused ones.</summary>
public sealed record TwoStepStatus(bool On, DateTime? Since, int RecoveryCodesLeft);

/// <summary>What an authenticator app needs. Shown to the person once and never logged: whoever has it makes the codes.</summary>
public sealed record TwoStepSetup(string Key, string AppAddress);

public enum TwoStepCheck { Wrong = 0, Right = 1 }

/// <summary>
/// AUTH-SECOND-STEP: an account's authenticator app and its recovery codes. It checks codes but doesn't slow anybody down
/// and starts no session: signing in goes through <see cref="IIdentityService.FinishSecondStepAsync"/>, and a signed-in
/// person's code through <see cref="IIdentityService.CheckOwnCodeAsync"/>, which both do the counting.
/// </summary>
public interface ITwoStepService
{
    Task<TwoStepStatus> GetStatusAsync(Guid userId, CancellationToken ct);

    /// <summary>Whether somebody with this role can't work without it (the setting <c>SecondStep:RequiredForAdmins</c>).</summary>
    bool IsRequiredFor(string role);

    /// <summary>Makes a new key to scan, for this session and for <see cref="Services.TwoStepRules.SetupLifetime"/>. Nothing
    /// is asked for yet, and an app that is in use goes on working.</summary>
    Task<TwoStepSetup> OfferKeyAsync(Guid userId, CancellationToken ct);

    /// <summary>With a right code of the offered key: switches the step on and returns new recovery codes, the only time
    /// they can be read. Null when the code is wrong.</summary>
    Task<IReadOnlyList<string>?> ConfirmAsync(Guid userId, string code, CancellationToken ct);

    /// <summary>Whether the code is right, and uses it up: the same one never works twice, also not for two requests at
    /// the same moment.</summary>
    Task<TwoStepCheck> CheckAsync(Guid userId, string code, bool isRecoveryCode, CancellationToken ct);

    /// <summary>New recovery codes; the old ones stop working.</summary>
    Task<IReadOnlyList<string>> RenewRecoveryCodesAsync(Guid userId, CancellationToken ct);

    /// <summary>Switches it off and deletes the key and the recovery codes; no session counts as checked any more. Answers
    /// the id of the account it was switched off for, and nothing when it wasn't on.</summary>
    Task<Guid?> TurnOffAsync(Guid userId, CancellationToken ct);
}
