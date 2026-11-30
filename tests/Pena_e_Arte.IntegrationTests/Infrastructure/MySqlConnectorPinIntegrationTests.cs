using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Hangfire;
using Hangfire.MySql;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// MySqlConnector is pinned directly in Pena_e_Arte.Infrastructure.csproj (2.6.1, 30 Nov 2026). Two packages pull it in
/// with open-ended ranges: Pomelo.EntityFrameworkCore.MySql (EF Core) and Hangfire.MySqlStorage (background jobs). A check
/// through Pomelo alone would miss a Hangfire break, so these tests cover both routes against real MySQL, on a database
/// built from scratch by the real migrations: the loaded connector version, Hangfire start-up (server registration,
/// recurring-job registration, a job processed end to end), and a charset round trip through each route.
/// </summary>
public sealed class MySqlConnectorPinIntegrationTests : IAsyncLifetime
{
    // Albanian diacritics plus characters outside the Basic Multilingual Plane: a utf8 (3-byte) column or connection
    // would reject the emoji, a latin1 one the diacritics. Used for the app's own (utf8mb4) tables.
    private const string RoundTripText = "Pena e Artë, çmimi për seancë 🖋️🔥 Tiranë";

    // The hangfire_ tables are utf8 (3-byte) by the AddHangfireSchema migration's design, so a 4-byte emoji is
    // rejected there on any connector version (seen on 2.4.0 and 2.6.1 alike). The Hangfire route therefore checks
    // the Albanian diacritics only.
    private const string HangfireRoundTripText = "Pena e Artë, çmimi për seancë, Tiranë";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"pin_{Guid.NewGuid():N}";

    private string ConnectionString =>
        $"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;";

    private AppDbContext CreateContext(Guid? tenantId = null)
    {
        CurrentTenantService tenant = new();
        if (tenantId is Guid id) tenant.SetTenant(id);
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(ConnectionString, DatabaseServerVersion.MySql)
            .Options;
        return new AppDbContext(options, tenant);
    }

    // Same storage options as InfrastructureServiceExtensions: the hangfire_ tables come from the
    // AddHangfireSchema migration, never from the library's own installer. The connection-string tweaks mirror
    // BuildHangfireConnectionString (internal to the Unit tests assembly). Only the queue poll interval is shorter,
    // so the test does not wait out the 15-second default.
    private MySqlStorage CreateHangfireStorage()
    {
        string hangfireConnectionString = new MySqlConnectionStringBuilder(ConnectionString)
        {
            AllowUserVariables = true,
            UseXaTransactions = false,
        }.ConnectionString;

        return new MySqlStorage(hangfireConnectionString, new MySqlStorageOptions
        {
            TablesPrefix = "hangfire_",
            PrepareSchemaIfNecessary = false,
            QueuePollInterval = TimeSpan.FromSeconds(1),
        });
    }

    public async Task InitializeAsync()
    {
        // Every migration, from an empty database, the same call Program.cs and the K8s migration Job make.
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task MigrationsFromScratch_LeaveNothingPending()
    {
        await using AppDbContext ctx = CreateContext();

        IEnumerable<string> pending = await ctx.Database.GetPendingMigrationsAsync();
        IEnumerable<string> applied = await ctx.Database.GetAppliedMigrationsAsync();

        pending.Should().BeEmpty();
        applied.Should().Contain(name => name.EndsWith("_AddHangfireSchema"));
    }

    [Fact]
    public void TheLoadedConnector_IsAtLeastThePinnedVersion()
    {
        // The assembly version stays at 2.0.0.0 across MySqlConnector 2.x; the file version carries the release.
        string? fileVersion = typeof(MySqlConnection).Assembly.GetCustomAttribute<AssemblyFileVersionAttribute>()?.Version;

        fileVersion.Should().NotBeNull();
        Version.Parse(fileVersion!).Should().BeGreaterThanOrEqualTo(new Version(2, 6, 1));
    }

    [Fact]
    public async Task CharsetRoundTrip_ThroughEfCore_KeepsDiacriticsAndEmoji()
    {
        Guid studioId = Guid.NewGuid();

        await using (AppDbContext write = CreateContext())
        {
            write.Studios.Add(new Studio
            {
                Id = studioId,
                Name = RoundTripText,
                Description = RoundTripText,
                Slug = studioId.ToString("N")[..8],
                CountryCode = "AL",
                Currency = "ALL",
            });
            await write.SaveChangesAsync();
        }

        await using AppDbContext read = CreateContext(studioId);
        Studio stored = await read.Studios.AsNoTracking().SingleAsync(s => s.Id == studioId);

        stored.Name.Should().Be(RoundTripText);
        stored.Description.Should().Be(RoundTripText);
    }

    [Fact]
    public async Task HangfireStartsOnThePinnedConnector_RegistersAndProcessesAJob_WithTheTextIntact()
    {
        MySqlStorage storage = CreateHangfireStorage();
        string marker = Guid.NewGuid().ToString("N");
        string argument = $"{marker}|{HangfireRoundTripText}";

        // Recurring-job registration is what the migration Job does at start-up (hangfire_set plus the distributed lock).
        RecurringJobManager recurring = new(storage);
        recurring.AddOrUpdate($"pin-probe-{marker}", () => PinProbeJob.Record("recurring"), Cron.Never());

        using (IStorageConnection connection = storage.GetConnection())
        {
            connection.GetRecurringJobs().Should().Contain(job => job.Id == $"pin-probe-{marker}");
        }

        BackgroundJobClient client = new(storage);
        string jobId = client.Enqueue(() => PinProbeJob.Record(argument));

        BackgroundJobServerOptions serverOptions = new()
        {
            ServerName = $"pin-probe-{marker}",
            WorkerCount = 1,
            Queues = ["default"],
        };

        using (BackgroundJobServer server = new(serverOptions, storage))
        {
            IMonitoringApi monitoring = storage.GetMonitoringApi();

            bool registered = await WaitUntilAsync(() =>
                monitoring.Servers().Any(s => s.Name.StartsWith($"pin-probe-{marker}", StringComparison.Ordinal)));
            registered.Should().BeTrue("the Hangfire server should announce itself in hangfire_server");

            bool succeeded = await WaitUntilAsync(() =>
                monitoring.JobDetails(jobId)?.History.FirstOrDefault()?.StateName == "Succeeded");
            succeeded.Should().BeTrue("the enqueued job should be fetched and run to Succeeded");

            server.SendStop();
        }

        PinProbeJob.Received.Should().Contain(argument, "the job argument went through hangfire_job and back unchanged");
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(60);
        while (DateTime.UtcNow < deadline)
        {
            if (condition()) return true;
            await Task.Delay(250);
        }

        return condition();
    }
}

// Public and static so Hangfire's default activator can invoke it from the stored job.
public static class PinProbeJob
{
    public static ConcurrentBag<string> Received { get; } = [];

    public static void Record(string value) => Received.Add(value);
}
