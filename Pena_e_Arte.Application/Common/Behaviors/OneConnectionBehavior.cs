using MediatR;
using Pena_e_Arte.Application.Persistence;

namespace Pena_e_Arte.Application.Common.Behaviors;

/// <summary>
/// For requests marked <see cref="IHoldsOneConnection"/>, opens the request's database connection before the handler
/// and closes it afterwards, so every query in the handler shares one pooled connection. EF Core otherwise opens and
/// closes the connection per query, and MySqlConnector resets a pooled connection on every open: one round trip
/// (~5.5 ms Hetzner to DigitalOcean) per query. Requests without the marker pass straight through.
/// Registered last in Program.cs, so it wraps only the handler, and it never starts or changes a transaction.
/// </summary>
public class OneConnectionBehavior<TRequest, TResponse>(IAppDbConnectionScope connection)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken ct)
    {
        if (request is not IHoldsOneConnection)
            return await next(ct);

        await using IAsyncDisposable hold = await connection.HoldOpenAsync(ct);
        return await next(ct);
    }
}
