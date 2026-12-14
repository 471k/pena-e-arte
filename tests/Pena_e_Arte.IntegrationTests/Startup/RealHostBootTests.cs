using System.Reflection;
using FluentAssertions;
using FluentValidation;
using Hangfire;
using Hangfire.Common;
using MediatR;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Xunit.Abstractions;

namespace Pena_e_Arte.IntegrationTests.Startup;

/// <summary>
/// FU6 (6 Dec 2026): the REAL host, built by Program.cs through <see cref="WebApplicationFactory{TEntryPoint}"/>, with
/// every MediatR handler, validator, hosted service and Hangfire job taken from its container. The endpoint tests
/// build their hosts by hand and register only what each test needs, so a service missing from the app's own
/// registration passed them all and failed in production (#538). This is the one place the app's registration itself
/// is run.
/// </summary>
public sealed class RealHostFixture : IAsyncLifetime
{
    private readonly DatabaseFixture _database = new();
    private RealHostFactory? _factory;

    // Program.cs configures process-wide state, as an app that owns its process may: Hangfire's job activator, storage
    // and global filters. A test process is shared. Left in place, Hangfire's activator pointed at
    // this host's container after it was disposed, and every other test that runs a Hangfire server then failed to
    // run its jobs (MySqlConnectorPinIntegrationTests, HangfirePoolCapIntegrationTests). So: remember, then put back.
    private JobActivator? _activatorBefore;
    private JobStorage? _storageBefore;
    private List<object> _filtersBefore = [];

    public IServiceProvider Services => _factory!.Services;

    public HttpClient CreateClient() => _factory!.CreateClient();

    /// <summary>The app's own hosted services (and Hangfire's server): registered, but not started here.</summary>
    public IReadOnlyList<ServiceDescriptor> BackgroundServices => _factory!.BackgroundServices;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        _activatorBefore = JobActivator.Current;
        _storageBefore = CurrentStorageOrNull();
        _filtersBefore = GlobalJobFilters.Filters.Select(f => f.Instance).ToList();
        _factory = new RealHostFactory(_database.ConnectionString);
        // Boots the host: Program.cs's registration, the middleware pipeline and the endpoint mapping all run.
        _ = _factory.Services;
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null) await _factory.DisposeAsync();

        JobActivator.Current = _activatorBefore;
        JobStorage.Current = _storageBefore!;
        foreach (object added in GlobalJobFilters.Filters.Select(f => f.Instance).Except(_filtersBefore).ToList())
            GlobalJobFilters.Filters.Remove(added);

        await _database.DisposeAsync();
    }

    // The getter throws while no storage has been set, which is the usual state in this test process.
    private static JobStorage? CurrentStorageOrNull()
    {
        try { return JobStorage.Current; }
        catch (InvalidOperationException) { return null; }
    }
}

/// <summary>
/// Not in parallel with anything: while the real host is up, Hangfire's process-wide activator is its own, so a test
/// that starts a Hangfire server in that window would bind to a container about to be disposed. xUnit runs
/// non-parallel collections after the parallel ones, one at a time.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RealHostCollection : ICollectionFixture<RealHostFixture>
{
    public const string Name = "RealHost";
}

public sealed class RealHostFactory(string connectionString) : WebApplicationFactory<Program>
{
    private readonly List<ServiceDescriptor> _backgroundServices = [];

    public IReadOnlyList<ServiceDescriptor> BackgroundServices => _backgroundServices;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Not "Development": that name turns on user secrets, and a developer's own keys must never reach a test.
        builder.UseEnvironment("Testing");

        // UseSetting, not ConfigureAppConfiguration: Program.cs reads these while it registers services
        // (AddInfrastructure, AddApiAuthentication), which is before a late configuration source is applied.
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Redis:ConnectionString", "127.0.0.1:6379");
        builder.UseSetting("Jwt:SecretKey", "test-secret-key-must-be-at-least-32-chars!");
        builder.UseSetting("Jwt:Issuer", "test-issuer");
        builder.UseSetting("Jwt:Audience", "test-audience");
        // The fixture's database is created from the model, so there is nothing to migrate, and the recurring-job
        // registration (the same block in Program.cs) needs Hangfire's tables, which only the migrations create.
        builder.UseSetting("Migrations:ApplyOnStartup", "false");
        // W9: Billing:Provider has no default outside Development, so a host that is not "Development" must say it.
        // None: this host has no POK platform key, and BillingProviderStartupCheck lets it boot with no paid checkout.
        builder.UseSetting("Billing:Provider", "None");

        builder.ConfigureTestServices(services =>
        {
            // The app's own background services and Hangfire's server poll the database and Redis once started.
            // They stay out of the running host and are built from the container by the test instead, so their
            // registration is still proven. The framework's own (the web server itself) run as usual.
            foreach (ServiceDescriptor descriptor in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
            {
                if (IsFrameworkOwned(descriptor)) continue;
                _backgroundServices.Add(descriptor);
                services.Remove(descriptor);
            }
        });
    }

    private static bool IsFrameworkOwned(ServiceDescriptor descriptor)
    {
        Assembly? owner = descriptor.ImplementationType?.Assembly
            ?? descriptor.ImplementationInstance?.GetType().Assembly
            ?? descriptor.ImplementationFactory?.Method.DeclaringType?.Assembly;
        string name = owner?.GetName().Name ?? string.Empty;
        return name.StartsWith("Microsoft.", StringComparison.Ordinal);
    }
}

// Real clock only. The nightly clock sweep fakes the test process's clock with libfaketime, and the host factory
// that boots Program.cs waits for the app's entry point with a timed wait that then gives up at once ("Timed out
// waiting for the entry point to build the IHost after 00:05:00", in about a millisecond, on all seven moments
// including the midday control; sweep run of 7 Dec 2026 on ea1faad1). This is the only test that uses
// WebApplicationFactory, so it is the only one affected. What it checks (every handler, validator, job and hosted
// service can be built) does not depend on the time of day, so the sweep skips it (Clock=RealOnly, see
// clock-sweep.yml) and CI runs it on every pull request as before.
[Collection(RealHostCollection.Name)]
[Trait("Clock", "RealOnly")]
public sealed class RealHostBootTests(RealHostFixture host, ITestOutputHelper output)
{
    private static readonly Assembly[] AppAssemblies =
    [
        typeof(ValidationBehavior<,>).Assembly,   // Application
        typeof(AppointmentReminderJob).Assembly,  // Infrastructure
        typeof(Program).Assembly,                 // API
    ];

    private static readonly Type[] HandlerInterfaces =
    [
        typeof(IRequestHandler<,>), typeof(IRequestHandler<>), typeof(INotificationHandler<>), typeof(IStreamRequestHandler<,>),
    ];

    private static IEnumerable<Type> ConcreteTypes() => AppAssemblies
        .SelectMany(a => a.GetTypes())
        .Where(t => t is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false });

    private static IEnumerable<Type> ClosedInterfaces(Type type, params Type[] openInterfaces) => type.GetInterfaces()
        .Where(i => i.IsGenericType && openInterfaces.Contains(i.GetGenericTypeDefinition()));

    [Fact]
    public void EveryMediatRHandler_IsRegistered_AndCanBeBuilt()
    {
        using IServiceScope scope = host.Services.CreateScope();
        List<string> problems = [];
        int count = 0;

        foreach (Type handler in ConcreteTypes())
        {
            foreach (Type service in ClosedInterfaces(handler, HandlerInterfaces))
            {
                count++;
                Try(problems, $"{handler.Name} as {Describe(service)}", () =>
                    scope.ServiceProvider.GetServices(service).Any(s => s!.GetType() == handler)
                        ? null
                        : "not registered");
            }
        }

        output.WriteLine($"{count} handler registrations checked");
        count.Should().BeGreaterThan(300, "the enumeration must find the app's handlers, or this test proves nothing");
        problems.Should().BeEmpty();
    }

    [Fact]
    public void EveryRequest_HasAHandler()
    {
        using IServiceScope scope = host.Services.CreateScope();
        List<string> problems = [];
        int count = 0;

        foreach (Type request in ConcreteTypes().Concat(AppAssemblies.SelectMany(a => a.GetTypes()).Where(t => t is { IsValueType: true, IsEnum: false })))
        {
            foreach (Type contract in ClosedInterfaces(request, typeof(IRequest<>)))
            {
                count++;
                Type handler = typeof(IRequestHandler<,>).MakeGenericType(request, contract.GetGenericArguments()[0]);
                Try(problems, request.Name, () => scope.ServiceProvider.GetService(handler) is null ? "no handler" : null);
            }

            if (typeof(IRequest).IsAssignableFrom(request))
            {
                count++;
                Type handler = typeof(IRequestHandler<>).MakeGenericType(request);
                Try(problems, request.Name, () => scope.ServiceProvider.GetService(handler) is null ? "no handler" : null);
            }
        }

        output.WriteLine($"{count} requests checked");
        count.Should().BeGreaterThan(300);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void EveryValidator_IsRegistered_AndCanBeBuilt()
    {
        using IServiceScope scope = host.Services.CreateScope();
        List<string> problems = [];
        int count = 0;

        foreach (Type validator in ConcreteTypes())
        {
            foreach (Type service in ClosedInterfaces(validator, typeof(IValidator<>)))
            {
                count++;
                Try(problems, validator.FullName!, () =>
                    scope.ServiceProvider.GetServices(service).Any(s => s!.GetType() == validator)
                        ? null
                        : "not registered: ValidationBehavior never runs it");
            }
        }

        output.WriteLine($"{count} validators checked");
        count.Should().BeGreaterThan(150);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void EveryHangfireJob_CanBeBuiltFromTheContainer()
    {
        using IServiceScope scope = host.Services.CreateScope();
        List<string> problems = [];
        List<Type> jobs = typeof(AppointmentReminderJob).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false, IsNested: false }
                && t.Namespace == typeof(AppointmentReminderJob).Namespace
                && t.Name.EndsWith("Job", StringComparison.Ordinal))
            .ToList();

        foreach (Type job in jobs)
        {
            // A job class is not registered: Hangfire takes it from the container if it is there and builds it from
            // the container if not, so what must hold is that every constructor argument resolves.
            Try(problems, job.Name, () =>
            {
                ActivatorUtilities.GetServiceOrCreateInstance(scope.ServiceProvider, job);
                return null;
            });
        }

        output.WriteLine($"{jobs.Count} jobs checked");
        jobs.Count.Should().BeGreaterThanOrEqualTo(30);
        problems.Should().BeEmpty();
    }

    [Fact]
    public void EveryBackgroundService_CanBeBuiltFromTheContainer()
    {
        List<string> problems = [];

        foreach (ServiceDescriptor descriptor in host.BackgroundServices)
        {
            string name = descriptor.ImplementationType?.Name
                ?? descriptor.ImplementationFactory?.Method.DeclaringType?.FullName
                ?? "hosted service";
            Try(problems, name, () =>
            {
                object built = descriptor.ImplementationType is not null
                    ? ActivatorUtilities.CreateInstance(host.Services, descriptor.ImplementationType)
                    : descriptor.ImplementationFactory!(host.Services);
                output.WriteLine($"built {built.GetType().FullName}");
                (built as IDisposable)?.Dispose();
                return null;
            });
        }

        host.BackgroundServices.Count.Should().BeGreaterThanOrEqualTo(2, "the app's broadcast service and Hangfire's server");
        problems.Should().BeEmpty();
    }

    /// <summary>
    /// RUN11 (14 Dec 2026): the old Stripe Connect webhook is removed. It was anonymous, and its commands matched a
    /// payment by id whatever provider it belonged to, so nothing may answer on this path again.
    /// </summary>
    [Theory]
    [InlineData("/api/v1/webhooks/stripe/connect")]
    [InlineData("/api/v1/webhooks/stripe/billing")]
    public async Task StripeWebhooks_AreGone_AndAnswer404(string path)
    {
        using HttpClient client = host.CreateClient();
        using StringContent body = new("{}", System.Text.Encoding.UTF8, "application/json");

        HttpResponseMessage response = await client.PostAsync(path, body);

        response.StatusCode.Should().Be(System.Net.HttpStatusCode.NotFound);
        host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => e.RoutePattern.RawText ?? string.Empty)
            .Should().NotContain(route => route.Contains("webhooks/stripe", StringComparison.OrdinalIgnoreCase));
    }

    private static void Try(List<string> problems, string what, Func<string?> check)
    {
        try
        {
            string? problem = check();
            if (problem is not null) problems.Add($"{what}: {problem}");
        }
        catch (Exception ex)
        {
            problems.Add($"{what}: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static string Describe(Type service) =>
        $"{service.Name.Split('`')[0]}<{string.Join(", ", service.GetGenericArguments().Select(a => a.Name))}>";
}
