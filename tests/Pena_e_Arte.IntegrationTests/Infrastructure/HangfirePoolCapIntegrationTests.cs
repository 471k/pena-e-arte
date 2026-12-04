using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using FluentAssertions;
using Hangfire;
using Hangfire.MySql;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Infrastructure.Extensions;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Xunit.Abstractions;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// Hangfire's storage pool has its own cap (<see cref="DatabasePoolCaps.HangfireMaxPoolSizePerPod"/>), sized so that
/// every API pod in both environments fits under the shared cluster's max_connections. A cap that starves Hangfire
/// turns into jobs waiting on the pool and, past the 15 s connection timeout, failing. This runs the production
/// shape against real MySQL on a migrated database: the real <see cref="InfrastructureServiceExtensions.BuildHangfireConnectionString"/>,
/// <see cref="DatabasePoolCaps.HangfireWorkersPerServer"/> workers kept busy with jobs that hold their fetched
/// connection while the server's background processes poll far faster than in production and delayed jobs move through
/// the scheduler, which must peak below the cap with room left for request-path enqueues; then a burst on top
/// (request-style enqueues from several threads, recurring-job triggers, dashboard reads), which may queue for a
/// connection but must never time out. Peaks come from MySqlConnector's own pool metrics.
/// </summary>
public sealed class HangfirePoolCapIntegrationTests : IAsyncLifetime
{
    private const int HeldJobs = 20;
    private const int DelayedJobs = 5;
    private const int Producers = 4;
    private const int JobsPerProducer = 10;
    private const int RecurringTriggers = 5;

    // Connections the cap must still have free when every worker is busy: request handlers enqueue through the
    // Hangfire pool, and so does the dashboard.
    private const int RequestPathHeadroom = 2;

    private readonly ITestOutputHelper _output;

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"hfcap_{Guid.NewGuid():N}";

    public HangfirePoolCapIntegrationTests(ITestOutputHelper output) => _output = output;

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private AppDbContext CreateContext()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(ConnectionString, DatabaseServerVersion.MySql)
            .Options;
        return new AppDbContext(options, new CurrentTenantService());
    }

    public async Task InitializeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    // Real clock only: the nightly clock sweep fakes the clock of the test process, not MySQL's, and with the two days
    // or years apart this test fills the whole Hangfire pool (phase A peak 16 of 16 at all seven faked moments on
    // 1 and 3 Dec 2026, every job done, no wait timeout), against at most 14 on the real clock in CI. Production's
    // app and database clocks agree, so the sweep skips this test (Clock=RealOnly, see clock-sweep.yml).
    [Fact]
    [Trait("Clock", "RealOnly")]
    public async Task BusyWorkersAndBackgroundProcesses_FitInsideTheCap_AndABurstOnTopNeverTimesOut()
    {
        using HangfirePoolMeter meter = new(_databaseName);
        string marker = Guid.NewGuid().ToString("N");

        // The production connection string as AddInfrastructure builds it, pointed at the test database.
        string hangfireConnectionString = InfrastructureServiceExtensions.BuildHangfireConnectionString(ConnectionString);
        MySqlStorage storage = new(hangfireConnectionString, new MySqlStorageOptions
        {
            TablesPrefix = "hangfire_",
            PrepareSchemaIfNecessary = false,
            // Faster than production (15 s, 1 h, 5 min) so the fetch loop and the expiration and counter processes
            // run far more often than they do in production.
            QueuePollInterval = TimeSpan.FromSeconds(1),
            JobExpirationCheckInterval = TimeSpan.FromSeconds(5),
            CountersAggregateInterval = TimeSpan.FromSeconds(5),
        });

        BackgroundJobClient client = new(storage);
        RecurringJobManager recurring = new(storage);
        string recurringId = $"pool-cap-{marker}";
        recurring.AddOrUpdate(recurringId, () => PoolCapProbeJob.Run(marker, 200), Cron.Never());

        BackgroundJobServerOptions serverOptions = new()
        {
            ServerName = $"pool-cap-{marker}",
            WorkerCount = DatabasePoolCaps.HangfireWorkersPerServer,
            Queues = ["default"],
            // Every server process polls once a second, against 15-30 s production defaults.
            SchedulePollingInterval = TimeSpan.FromSeconds(1),
            HeartbeatInterval = TimeSpan.FromSeconds(1),
            ServerCheckInterval = TimeSpan.FromSeconds(1),
            ServerTimeout = TimeSpan.FromSeconds(30),
            CancellationCheckInterval = TimeSpan.FromSeconds(1),
        };

        using BackgroundJobServer server = new(serverOptions, storage);
        IMonitoringApi monitoring = storage.GetMonitoringApi();

        // Phase A, the work the cap is sized for: every worker busy on a job that holds its fetched connection, delayed
        // jobs moving through the scheduler, and all of the server's background processes running.
        int phaseA = HeldJobs + DelayedJobs;
        for (int i = 0; i < HeldJobs; i++)
        {
            client.Enqueue(() => PoolCapProbeJob.Run(marker, 1500));
        }

        for (int i = 0; i < DelayedJobs; i++)
        {
            client.Schedule(() => PoolCapProbeJob.Run(marker, 500), TimeSpan.FromSeconds(1));
        }

        bool phaseARan = await WaitUntilAsync(() => PoolCapProbeJob.Completed(marker) >= phaseA, TimeSpan.FromSeconds(120));
        long phaseAPeak = meter.PeakUsed;
        meter.ResetPeaks();

        // Phase B, a burst far beyond production (339 jobs a day, at most 3 running at once, on 1 Dec 2026): the same
        // busy workers plus several threads enqueueing every 50 ms, recurring-job triggers and dashboard reads.
        int expected = phaseA + HeldJobs + (Producers * JobsPerProducer) + RecurringTriggers;
        for (int i = 0; i < HeldJobs; i++)
        {
            client.Enqueue(() => PoolCapProbeJob.Run(marker, 1500));
        }

        Task[] producers = Enumerable.Range(0, Producers).Select(_ => Task.Run(async () =>
        {
            for (int i = 0; i < JobsPerProducer; i++)
            {
                client.Enqueue(() => PoolCapProbeJob.Run(marker, 200));
                await Task.Delay(50);
            }
        })).ToArray();

        Task triggers = Task.Run(async () =>
        {
            for (int i = 0; i < RecurringTriggers; i++)
            {
                recurring.Trigger(recurringId);
                await Task.Delay(300);
            }
        });

        using CancellationTokenSource dashboardStop = new();
        Task dashboard = Task.Run(async () =>
        {
            while (!dashboardStop.IsCancellationRequested)
            {
                monitoring.Servers();
                monitoring.GetStatistics();
                monitoring.EnqueuedJobs("default", 0, 20);
                await Task.Delay(200);
            }
        });

        await Task.WhenAll(producers);
        await triggers;
        bool allRan = await WaitUntilAsync(() => PoolCapProbeJob.Completed(marker) >= expected, TimeSpan.FromSeconds(120));
        await dashboardStop.CancelAsync();
        await dashboard;
        server.SendStop();

        _output.WriteLine(
            $"Hangfire pool: cap {DatabasePoolCaps.HangfireMaxPoolSizePerPod}, workers {DatabasePoolCaps.HangfireWorkersPerServer}; " +
            $"phase A peak in use {phaseAPeak}; burst peak in use {meter.PeakUsed}, peak opening or waiting {meter.PeakPending}; " +
            $"wait timeouts {meter.Timeouts}; jobs completed {PoolCapProbeJob.Completed(marker)}/{expected}; pools [{string.Join(" | ", meter.PoolNames)}]");

        phaseARan.Should().BeTrue($"the {phaseA} phase A jobs should complete");
        meter.PoolNames.Should().ContainSingle("the meter counts this test's Hangfire pool and no other test's");
        phaseAPeak.Should().BeGreaterThanOrEqualTo(DatabasePoolCaps.HangfireWorkersPerServer, "every worker held a connection in phase A");
        phaseAPeak.Should().BeLessThanOrEqualTo(
            DatabasePoolCaps.HangfireMaxPoolSizePerPod - RequestPathHeadroom,
            "busy workers and the background processes must leave room in the cap for request-path enqueues and the dashboard");
        allRan.Should().BeTrue($"all {expected} jobs should complete; {PoolCapProbeJob.Completed(marker)} did");
        meter.Timeouts.Should().Be(0, "a burst may queue for a Hangfire connection, but no request may time out waiting for one");
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(250);
        }

        return condition();
    }

    /// <summary>
    /// Listens to MySqlConnector's pool instruments and keeps running totals for the pool whose name carries the Hangfire
    /// connection string's own option (Use XA Transactions=False) and this test's own database. Not AllowUserVariables:
    /// Pomelo sets that on EF Core's connection string too, and counting the EF pool's events would skew the totals. The
    /// database name matters because the meter is process-wide: another test class building a Hangfire connection string
    /// (ArtistInviteHangfireStorageIntegrationTests) can run at the same time, and its connections pushed phase A to 15
    /// on 4 Dec 2026 (CI and local) once new test classes changed the parallel schedule.
    /// </summary>
    private sealed class HangfirePoolMeter : IDisposable
    {
        private readonly MeterListener _listener = new();
        private readonly ConcurrentDictionary<string, byte> _pools = new();
        private readonly object _gate = new();
        private long _used;
        private long _idle;
        private long _pending;

        public long PeakUsed { get; private set; }
        public long PeakOpen { get; private set; }
        public long PeakPending { get; private set; }
        public long Timeouts { get; private set; }
        public IReadOnlyCollection<string> PoolNames => _pools.Keys.ToArray();

        public void ResetPeaks()
        {
            lock (_gate)
            {
                PeakUsed = _used;
                PeakOpen = _used + _idle;
                PeakPending = _pending;
            }
        }

        private readonly string _database;

        public HangfirePoolMeter(string database)
        {
            _database = database;
            _listener.InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Meter.Name == "MySqlConnector")
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            };
            _listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Record(instrument.Name, value, tags));
            _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Record(instrument.Name, value, tags));
            _listener.Start();
        }

        private void Record(string instrument, long value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            string? pool = null;
            string? state = null;
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                if (tag.Key == "pool.name") pool = tag.Value?.ToString();
                else if (tag.Key == "state") state = tag.Value?.ToString();
            }

            if (pool is null
                || !pool.Replace(" ", "", StringComparison.Ordinal).Contains("UseXATransactions=False", StringComparison.OrdinalIgnoreCase)
                || !pool.Contains($"Database={_database};", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _pools.TryAdd(pool, 0);
            lock (_gate)
            {
                switch (instrument)
                {
                    case "db.client.connections.usage" when state == "used":
                        _used += value;
                        break;
                    case "db.client.connections.usage" when state == "idle":
                        _idle += value;
                        break;
                    case "db.client.connections.pending_requests":
                        _pending += value;
                        break;
                    case "db.client.connections.timeouts":
                        Timeouts += value;
                        break;
                    default:
                        return;
                }

                PeakUsed = Math.Max(PeakUsed, _used);
                PeakOpen = Math.Max(PeakOpen, _used + _idle);
                PeakPending = Math.Max(PeakPending, _pending);
            }
        }

        public void Dispose() => _listener.Dispose();
    }
}

// Public and static so Hangfire's default activator can invoke it from the stored job. Each job holds its worker
// (and the fetched job's connection) for the given time, as a real job doing work would.
public static class PoolCapProbeJob
{
    private static readonly ConcurrentDictionary<string, int> CompletedByRun = new();

    public static void Run(string runMarker, int holdMilliseconds)
    {
        Thread.Sleep(holdMilliseconds);
        CompletedByRun.AddOrUpdate(runMarker, 1, (_, count) => count + 1);
    }

    public static int Completed(string runMarker) => CompletedByRun.TryGetValue(runMarker, out int count) ? count : 0;
}
