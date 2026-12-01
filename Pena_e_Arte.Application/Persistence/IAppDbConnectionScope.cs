namespace Pena_e_Arte.Application.Persistence;

/// <summary>
/// Keeps the request's <see cref="IAppDbContext"/> connection open across several queries, so they share one pooled
/// connection and pay MySqlConnector's reset-on-open round trip once instead of once per query. Used only by
/// <c>OneConnectionBehavior</c>, for requests marked <c>IHoldsOneConnection</c>.
/// </summary>
public interface IAppDbConnectionScope
{
    /// <summary>
    /// Opens the connection if it is not already open, and returns a handle that closes it on dispose only if this
    /// call opened it. An already-open connection (a transaction, an outer hold) is left exactly as it was.
    /// </summary>
    Task<IAsyncDisposable> HoldOpenAsync(CancellationToken ct);
}
