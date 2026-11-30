using FluentAssertions;
using Hangfire;
using Hangfire.MySql;
using Hangfire.Storage;
using Hangfire.Storage.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using NSubstitute;
using Pena_e_Arte.Application.Artists.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// Regression test for the 30 Nov 2026 defect: the hangfire_ tables are 3-byte utf8 (AddHangfireSchema), so an
/// invite enqueued with the typed first name "Ana 🌸" threw after the artist was saved, and no invite was ever
/// queued. Everything here is real except the outside world: a database built by the real migrations (the only
/// place the hangfire_ tables exist), real Hangfire MySQL storage, the real JobScheduler and CreateArtistHandler,
/// and a real Hangfire server that runs the stored job. A mocked IBackgroundJobClient would prove nothing about
/// the column charset.
/// </summary>
public sealed class ArtistInviteHangfireStorageIntegrationTests : IAsyncLifetime
{
    private const string EmojiFirstName = "Ana 🌸";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"inv_{Guid.NewGuid():N}";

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

    // Same storage options as InfrastructureServiceExtensions (tables from the migration, never the library's
    // installer) and the same connection-string tweaks as BuildHangfireConnectionString; see
    // MySqlConnectorPinIntegrationTests. Only the poll interval is shorter, so the test does not wait 15 s.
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
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task CreateArtist_WithAnEmojiInTheFirstName_QueuesTheInviteInRealHangfireStorage_AndTheJobSendsIt()
    {
        Guid studioId = Guid.NewGuid();
        await using (AppDbContext seed = CreateContext())
        {
            seed.Studios.Add(new Studio
            {
                Id = studioId,
                Name = "Ink Studio",
                Slug = studioId.ToString("N")[..8],
                CountryCode = "AL",
                Currency = "ALL",
            });
            await seed.SaveChangesAsync();
        }

        MySqlStorage storage = CreateHangfireStorage();
        JobScheduler scheduler = new(
            new BackgroundJobClient(storage), Substitute.For<IConnectionMultiplexer>(), NullLogger<JobScheduler>.Instance);

        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.CreateUserAsync(default!, default!, default!, default, default)
            .ReturnsForAnyArgs((true, Guid.NewGuid(), Array.Empty<string>()));
        identity.GeneratePasswordResetTokenAsync(Arg.Any<string>()).Returns((true, "reset-token", (string?)null));

        string email = $"{Guid.NewGuid():N}@artist.test";
        CurrentTenantService tenant = new();
        tenant.SetTenant(studioId);
        ArtistResponse created;
        await using (AppDbContext requestDb = CreateContext(studioId))
        {
            CreateArtistHandler handler = new(requestDb, tenant, identity, scheduler, Substitute.For<IPlanLimitService>());

            // Before the fix this threw from the enqueue (3-byte column, 4-byte argument), after SaveChanges.
            created = await handler.Handle(
                new CreateArtistCommand(new CreateArtistRequest(EmojiFirstName, "Lima", email, null)), default);
        }

        await using (AppDbContext read = CreateContext(studioId))
        {
            Artist stored = await read.Artists.AsNoTracking().SingleAsync(a => a.Id == created.Id);
            stored.FirstName.Should().Be(EmojiFirstName, "the app's own tables are utf8mb4");
        }

        IMonitoringApi monitoring = storage.GetMonitoringApi();
        KeyValuePair<string, EnqueuedJobDto> queued = monitoring.EnqueuedJobs("default", 0, 10)
            .Should().ContainSingle(j => j.Value.Job.Type == typeof(SendArtistInviteJob)).Subject;
        queued.Value.Job.Args.Should().NotContain(a => a is string, "no typed text may reach hangfire_job");
        queued.Value.Job.Args[0].Should().Be(created.Id);

        // Run the stored job through a real server: it has no tenant, reads the artist by id, and sends.
        INotificationService notifications = Substitute.For<INotificationService>();
        IEmailRenderer renderer = Substitute.For<IEmailRenderer>();
        renderer.RenderArtistInvite(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()).Returns("<html/>");
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.tattooos.co");

        BackgroundJobServerOptions serverOptions = new()
        {
            ServerName = $"invite-probe-{Guid.NewGuid():N}",
            WorkerCount = 1,
            Queues = ["default"],
            Activator = new InviteJobActivator(() => new SendArtistInviteJob(
                identity, notifications, renderer, settings, CreateContext(), NullLogger<SendArtistInviteJob>.Instance)),
        };

        using (BackgroundJobServer server = new(serverOptions, storage))
        {
            bool succeeded = await WaitUntilAsync(() =>
                monitoring.JobDetails(queued.Key)?.History.FirstOrDefault()?.StateName == "Succeeded");
            succeeded.Should().BeTrue("the stored invite job should be fetched and run to Succeeded");
            server.SendStop();
        }

        renderer.Received(1).RenderArtistInvite(EmojiFirstName, "Ink Studio", Arg.Any<string>(), false);
        await notifications.Received(1).SendEmailAsync(email, "You've been invited to Ink Studio", "<html/>", Arg.Any<CancellationToken>());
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

    private sealed class InviteJobActivator(Func<SendArtistInviteJob> create) : JobActivator
    {
        public override object ActivateJob(Type jobType) =>
            jobType == typeof(SendArtistInviteJob) ? create() : base.ActivateJob(jobType);
    }
}
