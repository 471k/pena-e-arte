namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>Whose tries were counted together: one email from one network, or one email from everywhere.</summary>
public enum SignInPaceScope { None = 0, Pair = 1, Account = 2 }

/// <summary>
/// <c>Refused</c>: a wait is running, don't look at the password; <c>Wait</c> is what is left of it. Otherwise the
/// password may be checked, and <c>Wait</c> is the wait this try has started, which holds if the password is wrong (zero:
/// none). <c>Scope</c> and <c>Tries</c> say what started it. The default value is "go ahead".
/// </summary>
public readonly record struct SignInPaceAnswer(bool Refused, TimeSpan Wait, SignInPaceScope Scope, int Tries);

/// <summary>
/// Counts tries at a password, per email and network and per email (<see cref="Services.SignInPaceRules"/>), and says when
/// the next one has to wait. The same for an email nobody has. Kept in Redis (several API replicas); when Redis can't be
/// read, the try goes ahead and a warning is logged.
/// <para>The codes of the second step are counted the same way, with <see cref="Services.TwoStepRules.PaceName"/> in place
/// of the email.</para>
/// </summary>
public interface ISignInPace
{
    /// <summary>Asked before the password is looked at. Counts the try at once, so tries sent together count as many. A
    /// refused try isn't counted and doesn't lengthen the wait.</summary>
    Task<SignInPaceAnswer> TryAsync(string email, string? addressPrefix, CancellationToken ct);

    /// <summary>After a correct password, a password reset or a provider's sign-in: starts again from nothing. Never throws.</summary>
    Task ClearAsync(string email, string? addressPrefix, CancellationToken ct);
}
