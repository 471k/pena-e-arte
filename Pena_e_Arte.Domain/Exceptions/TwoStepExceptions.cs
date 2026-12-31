namespace Pena_e_Arte.Domain.Exceptions;

/// <summary>The code from the app, or a recovery code, isn't right. Two sentences, because only one of them has to do with
/// the phone's clock.</summary>
// TODO(marketing): the sentences.
public sealed class WrongTwoStepCodeException(bool isRecoveryCode) : BusinessRuleViolationException(
    isRecoveryCode
        ? "That recovery code isn't right, or it was used before."
        : "That code isn't right. Check the time on your phone and try the newest one.")
{
    public const string Code = "TWO_STEP_WRONG_CODE";
}

/// <summary>The time for the second step is over, or its tries are used up.</summary>
// TODO(marketing): the sentence.
public sealed class SecondStepOverException() : BusinessRuleViolationException("This took too long. Sign in again.")
{
    public const string Code = "SECOND_STEP_OVER";
}
