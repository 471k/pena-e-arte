using MySqlConnector;
using Pena_e_Arte.Infrastructure.Extensions;

namespace Pena_e_Arte.Infrastructure.Persistence;

/// <summary>
/// The connection-pool caps every API pod (and the migration Job) runs with: one MySqlConnector pool for EF Core and
/// one for Hangfire's storage, since Hangfire's connection string differs (see
/// <see cref="InfrastructureServiceExtensions.BuildHangfireConnectionString"/>). Production and staging share one
/// DigitalOcean cluster (max_connections 151), so these numbers are sized together across both environments; the
/// arithmetic lives in docs/claude/architecture.md ("Every connection pool has a real cap").
/// </summary>
public sealed record DatabasePoolCaps(
    string AppConnectionString,
    string HangfireConnectionString,
    int AppMaxPoolSize,
    int HangfireMaxPoolSize,
    int HangfireWorkerCount)
{
    /// <summary>Per-environment app cap, set in each overlay's ConfigMap as <c>Database__AppMaxPoolSize</c>.</summary>
    public const string AppMaxPoolSizeKey = "Database:AppMaxPoolSize";

    /// <summary>Hangfire workers per server (one server per pod). Pinned: Hangfire's default follows the CPU limit.</summary>
    public const int HangfireWorkersPerServer = 3;

    /// <summary>
    /// Hangfire's pool cap per pod, the same in every environment because the work is the same: each busy worker
    /// holds its fetched job's connection for the length of the job and takes a second one for state changes, and the
    /// server's background processes (heartbeat, watchdog, schedulers, expiration, counters) and request-path
    /// enqueues take short ones. HangfirePoolCapIntegrationTests runs that load and asserts the peak stays below this.
    /// </summary>
    public const int HangfireMaxPoolSizePerPod = 16;

    /// <summary>
    /// Builds the caps from the configured connection string. <paramref name="appMaxPoolSize"/> replaces the
    /// connection string's Maximum Pool Size when set; when it is null (local runs, CI) the string's own value stays.
    /// </summary>
    public static DatabasePoolCaps From(string connectionString, int? appMaxPoolSize)
    {
        if (appMaxPoolSize is <= 0)
        {
            throw new InvalidOperationException($"{AppMaxPoolSizeKey} must be a positive number when it is set.");
        }

        MySqlConnectionStringBuilder app = new(connectionString);
        if (appMaxPoolSize is int cap)
        {
            app.MaximumPoolSize = (uint)cap;
            app.MinimumPoolSize = Math.Min(app.MinimumPoolSize, app.MaximumPoolSize);
        }

        string appConnectionString = app.ConnectionString;
        string hangfireConnectionString = InfrastructureServiceExtensions.BuildHangfireConnectionString(appConnectionString);

        return new DatabasePoolCaps(
            appConnectionString,
            hangfireConnectionString,
            (int)app.MaximumPoolSize,
            (int)new MySqlConnectionStringBuilder(hangfireConnectionString).MaximumPoolSize,
            HangfireWorkersPerServer);
    }

    /// <summary>Connection strings carry the password, so this record must never be logged or serialised whole.</summary>
    public override string ToString() =>
        $"DatabasePoolCaps {{ AppMaxPoolSize = {AppMaxPoolSize}, HangfireMaxPoolSize = {HangfireMaxPoolSize}, HangfireWorkerCount = {HangfireWorkerCount} }}";
}
