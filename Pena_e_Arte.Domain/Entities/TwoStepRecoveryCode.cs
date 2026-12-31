namespace Pena_e_Arte.Domain.Entities;

/// <summary>AUTH-SECOND-STEP: one recovery code that hasn't been used. Using it deletes the row, so it works once.</summary>
public class TwoStepRecoveryCode
{
    private TwoStepRecoveryCode() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }

    /// <summary><see cref="Services.RecoveryCodes.Hash"/>. The code itself is stored nowhere.</summary>
    public string CodeHash { get; private set; } = string.Empty;

    public static TwoStepRecoveryCode Create(Guid userId, string codeHash) => new() { UserId = userId, CodeHash = codeHash };
}
