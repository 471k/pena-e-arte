using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Endpoints;

/// <summary>
/// TD11 (10 Dec 2026): the three health endpoints exactly as Program.cs registers and maps them
/// (<see cref="HealthCheckExtensions"/>), with the real database and health checks and a stub Vault. A sealed or
/// unreachable Vault turns <c>/health</c> into 200 "Degraded" (what uptime.yml alerts on) and leaves the pod probes,
/// <c>/health/live</c> and <c>/health/ready</c>, Healthy: a sealed Vault must never take a pod out of service.
/// </summary>
[Collection("Database")]
public class HealthEndpointsTests(DatabaseFixture fixture)
{
    [Theory]
    [InlineData(VaultHealthState.Sealed)]
    [InlineData(VaultHealthState.Unreachable)]
    [InlineData(VaultHealthState.NotInitialised)]
    public async Task VaultNotOk_HealthIs200Degraded_OneWord(VaultHealthState vault)
    {
        using IHost host = await BuildHost(vault);
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Degraded");
    }

    [Theory]
    [InlineData(VaultHealthState.Sealed)]
    [InlineData(VaultHealthState.Unreachable)]
    public async Task VaultNotOk_TheProbesStayHealthy(VaultHealthState vault)
    {
        using IHost host = await BuildHost(vault);
        using HttpClient client = host.GetTestServer().CreateClient();

        foreach (string path in new[] { "/health/live", "/health/ready" })
        {
            HttpResponseMessage response = await client.GetAsync(path);

            response.StatusCode.Should().Be(HttpStatusCode.OK, path);
            (await response.Content.ReadAsStringAsync()).Should().Be("Healthy", path);
        }
    }

    [Theory]
    [InlineData(VaultHealthState.Ok)]
    [InlineData(VaultHealthState.NotConfigured)]
    public async Task VaultOkOrNotConfigured_HealthIsHealthy(VaultHealthState vault)
    {
        using IHost host = await BuildHost(vault);
        using HttpClient client = host.GetTestServer().CreateClient();

        HttpResponseMessage response = await client.GetAsync("/health");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }

    [Fact]
    public async Task TheProbes_NeverAskVault()
    {
        IVaultHealthProbe probe = Substitute.For<IVaultHealthProbe>();
        probe.GetStateAsync(Arg.Any<CancellationToken>()).Returns(VaultHealthState.Sealed);
        using IHost host = await BuildHost(probe);
        using HttpClient client = host.GetTestServer().CreateClient();

        await client.GetAsync("/health/live");
        await client.GetAsync("/health/ready");
        await probe.DidNotReceive().GetStateAsync(Arg.Any<CancellationToken>());

        await client.GetAsync("/health");
        await probe.Received(1).GetStateAsync(Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(VaultHealthState.Sealed, "Degraded", "Vault is sealed")]
    [InlineData(VaultHealthState.NotConfigured, "Healthy", "No Vault configured")]
    public async Task TheAdminHealthPagesCoreChecks_AreTheSameThree_IncludingVault(
        VaultHealthState vault, string vaultStatus, string vaultDescription)
    {
        using IHost host = await BuildHost(vault);
        using IServiceScope scope = host.Services.CreateScope();
        CoreHealthChecks core = ActivatorUtilities.CreateInstance<CoreHealthChecks>(scope.ServiceProvider);

        IReadOnlyList<CoreCheckResult> checks = await core.RunAsync();

        checks.Select(c => c.Name).Should().BeEquivalentTo(PlatformHealthRules.CoreChecks);
        checks.Single(c => c.Name == "vault").Should().Be(new CoreCheckResult("vault", vaultStatus, vaultDescription));
        PlatformHealthRules.Core(checks).State.Should().Be(vault == VaultHealthState.Sealed ? "fail" : "ok");
    }

    private Task<IHost> BuildHost(VaultHealthState vault)
    {
        IVaultHealthProbe probe = Substitute.For<IVaultHealthProbe>();
        probe.GetStateAsync(Arg.Any<CancellationToken>()).Returns(vault);
        return BuildHost(probe);
    }

    private async Task<IHost> BuildHost(IVaultHealthProbe probe)
    {
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.IsConnected.Returns(true);

        IHostBuilder builder = new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder.UseTestServer();
                webBuilder.ConfigureServices(services =>
                {
                    services.AddRouting();
                    services.AddSingleton(redis);
                    services.AddSingleton(probe);
                    services.AddScoped(_ => fixture.CreateDbContext(Guid.NewGuid()));
                    services.AddApiHealthChecks();
                });
                webBuilder.Configure(app =>
                {
                    app.UseRouting();
                    app.UseEndpoints(endpoints => endpoints.MapApiHealthChecks());
                });
            });

        return await builder.StartAsync();
    }
}
