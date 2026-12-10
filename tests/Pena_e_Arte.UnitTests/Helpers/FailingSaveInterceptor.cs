using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Pena_e_Arte.UnitTests.Helpers;

/// <summary>
/// Makes the next save that matches <see cref="FailWhen"/> throw (a database failure), then lets every later save
/// through. Unarmed (the default) it does nothing. Used where a handler must survive a failed save after an outside
/// call already succeeded (#596 (e)).
/// </summary>
public sealed class FailingSaveInterceptor : SaveChangesInterceptor
{
    /// <summary>The save to fail, judged on the context's pending changes; null = no save fails.</summary>
    public Func<DbContext, bool>? FailWhen { get; set; }

    /// <summary>How many saves were failed.</summary>
    public int Failed { get; private set; }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        FailIfArmed(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        FailIfArmed(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    private void FailIfArmed(DbContext? context)
    {
        if (context is null || FailWhen is not { } failWhen || !failWhen(context))
            return;
        FailWhen = null;
        Failed++;
        throw new DbUpdateException("Simulated database failure.");
    }
}
