namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>How the first step was done.</summary>
public enum FirstStep { Password = 1, Provider = 2 }

/// <summary>Whose first step it was, and on which device (<see cref="IRequestSessionContext.DeviceLabel"/>).
/// <c>Account</c> stands for the account's password and settings at that moment: after a new password the ticket is over.</summary>
public sealed record TwoStepTicket(Guid UserId, FirstStep FirstStep, string DeviceLabel, string Account);

/// <summary>
/// AUTH-SECOND-STEP: what somebody holds between the two steps of signing in. Not a session: it opens nothing but the
/// question for the code. Kept in Redis for <see cref="Services.TwoStepRules.TicketLifetime"/>, as a hash.
/// <para>When Redis can't be reached, all of these throw <see cref="Exceptions.ServiceUnavailableException"/>: without
/// the ticket there is no second step, and nobody gets in without it.</para>
/// </summary>
public interface ITwoStepTickets
{
    Task<string> IssueAsync(TwoStepTicket ticket, CancellationToken ct);

    /// <summary>Null when it is used up, too old or was never one.</summary>
    Task<TwoStepTicket?> ReadAsync(string ticket, CancellationToken ct);

    /// <summary>Counts a try before the code is looked at, and says how many are left after it. Null when there was none
    /// left or the ticket is gone.</summary>
    Task<int?> CountTryAsync(string ticket, CancellationToken ct);

    /// <summary>Uses it up. True for exactly one caller.</summary>
    Task<bool> TakeAsync(string ticket, CancellationToken ct);
}
