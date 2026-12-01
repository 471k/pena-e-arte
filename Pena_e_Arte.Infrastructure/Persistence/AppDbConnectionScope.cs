using System.Data;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;

namespace Pena_e_Arte.Infrastructure.Persistence;

/// <summary>
/// <see cref="IAppDbConnectionScope"/> over the request's own <see cref="AppDbContext"/>. Opening through EF Core's
/// <c>Database.OpenConnectionAsync</c> tells EF the connection is held by the caller, so it stops closing it after
/// each query until <c>CloseConnectionAsync</c>. A connection that is already open (a transaction, an outer hold) is
/// never touched, and is never closed here.
/// </summary>
public sealed class AppDbConnectionScope(AppDbContext db) : IAppDbConnectionScope
{
    public async Task<IAsyncDisposable> HoldOpenAsync(CancellationToken ct)
    {
        if (db.Database.GetDbConnection().State != ConnectionState.Closed)
            return NothingToClose.Instance;

        await db.Database.OpenConnectionAsync(ct);
        return new CloseOnDispose(db);
    }

    private sealed class CloseOnDispose(AppDbContext db) : IAsyncDisposable
    {
        private bool _closed;

        public async ValueTask DisposeAsync()
        {
            if (_closed) return;
            _closed = true;
            await db.Database.CloseConnectionAsync();
        }
    }

    private sealed class NothingToClose : IAsyncDisposable
    {
        public static readonly NothingToClose Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
