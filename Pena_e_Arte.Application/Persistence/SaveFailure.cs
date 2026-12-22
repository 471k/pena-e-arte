using Microsoft.EntityFrameworkCore;

namespace Pena_e_Arte.Application.Persistence;

/// <summary>
/// Recognises a refused save in both shapes it comes in. A unique index gives a <see cref="DbUpdateException"/>. When
/// MySQL picks the save as the victim of a deadlock, EF wraps that exception in an <see cref="InvalidOperationException"/>
/// ("likely due to a transient failure"), because no retry strategy is configured. Either way nothing was saved.
/// </summary>
public static class SaveFailure
{
    public static bool Is(Exception ex) => ex is DbUpdateException || ex.InnerException is DbUpdateException;
}
