namespace Pena_e_Arte.Application.Common.Behaviors;

/// <summary>
/// Marks a MediatR request whose handler runs several database queries and should run them on one open connection
/// (see <see cref="OneConnectionBehavior{TRequest, TResponse}"/>). Opt-in on purpose.
/// <para>
/// <b>Never mark a request whose handler makes an external call</b> (a payment provider, an email or SMS send,
/// R2/S3, any HTTP call, a Hangfire enqueue that waits on something else): the connection would be held for the whole
/// of that call, which turns a few milliseconds saved into a pool slot held for somebody else's latency, and is how a
/// pool runs dry under load. Read-only handlers that only query the database are the intended use. The list of marked
/// requests, and why each is safe, is in docs/claude/architecture.md ("One database connection per marked handler").
/// </para>
/// </summary>
public interface IHoldsOneConnection;
