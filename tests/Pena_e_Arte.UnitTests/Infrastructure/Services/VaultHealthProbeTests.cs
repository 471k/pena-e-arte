using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.UnitTests.Infrastructure.Services;

/// <summary>
/// TD11: the Vault seal state behind /health (and the admin Health page). Vault's unauthenticated sys/health answer
/// maps to one state, a failure to answer is Unreachable (never an exception), the state is cached 30 s, and on /health
/// anything but Ok (or no Vault configured) is Degraded, never Unhealthy, so /health stays 200.
/// </summary>
public class VaultHealthProbeTests
{
    private readonly List<string> _requests = [];

    private VaultHealthProbe CreateSut(
        Func<HttpResponseMessage> respond, string address = "http://vault:8200", IDistributedCache? cache = null)
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(VaultHealthProbe.HttpClientName).Returns(_ => new HttpClient(new StubHandler(respond, _requests)));
        return new VaultHealthProbe(
            factory,
            Options.Create(new VaultOptions { Address = address, Token = "hvs.not-sent-to-sys-health" }),
            cache ?? NewCache(),
            NullLogger<VaultHealthProbe>.Instance);
    }

    private static MemoryDistributedCache NewCache() => new(Options.Create(new MemoryDistributedCacheOptions()));

    [Theory]
    [InlineData(HttpStatusCode.OK, VaultHealthState.Ok)]
    [InlineData(HttpStatusCode.ServiceUnavailable, VaultHealthState.Sealed)]
    [InlineData(HttpStatusCode.NotImplemented, VaultHealthState.NotInitialised)]
    [InlineData(HttpStatusCode.TooManyRequests, VaultHealthState.Unhealthy)]
    [InlineData(HttpStatusCode.InternalServerError, VaultHealthState.Unhealthy)]
    public async Task MapsVaultsAnswer(HttpStatusCode answer, VaultHealthState expected)
    {
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(answer));

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(expected);
    }

    [Fact]
    public async Task AsksTheUnauthenticatedHealthEndpoint_WithStandbyOk_AndNoToken()
    {
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.OK), address: "http://vault:8200/");

        await sut.GetStateAsync();

        _requests.Should().ContainSingle().Which.Should().Be("GET http://vault:8200/v1/sys/health?standbyok=true token=no");
    }

    [Fact]
    public async Task NoAnswer_IsUnreachable_NotAnException()
    {
        VaultHealthProbe sut = CreateSut(() => throw new HttpRequestException("connection refused"));

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(VaultHealthState.Unreachable);
    }

    [Fact]
    public async Task TheClientsOwnTimeout_IsUnreachable()
    {
        // HttpClient reports its Timeout as a TaskCanceledException the caller didn't ask for.
        VaultHealthProbe sut = CreateSut(() => throw new TaskCanceledException("timed out"));

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(VaultHealthState.Unreachable);
    }

    [Fact]
    public async Task TheCallersCancellation_IsNotSwallowed()
    {
        using CancellationTokenSource cts = new();
        await cts.CancelAsync();
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.OK));

        Func<Task> act = () => sut.GetStateAsync(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task NoVaultConfigured_IsNotConfigured_AndAsksNothing()
    {
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), address: "");

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(VaultHealthState.NotConfigured);
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAnswerIsCached_SoASecondCallDoesntAskVault()
    {
        MemoryDistributedCache cache = NewCache();
        HttpStatusCode answer = HttpStatusCode.ServiceUnavailable;
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(answer), cache: cache);

        VaultHealthState first = await sut.GetStateAsync();
        answer = HttpStatusCode.OK; // unsealed meanwhile: the cached state is served until it expires
        VaultHealthState second = await sut.GetStateAsync();

        first.Should().Be(VaultHealthState.Sealed);
        second.Should().Be(VaultHealthState.Sealed);
        _requests.Should().HaveCount(1);
        (await cache.GetStringAsync("health:vault")).Should().Be("Sealed");
    }

    [Fact]
    public async Task TheCacheEntry_ExpiresAfter30Seconds()
    {
        IDistributedCache cache = Substitute.For<IDistributedCache>();
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.OK), cache: cache);

        await sut.GetStateAsync();

        await cache.Received(1).SetAsync(
            "health:vault",
            Arg.Any<byte[]>(),
            Arg.Is<DistributedCacheEntryOptions>(o => o.AbsoluteExpirationRelativeToNow == TimeSpan.FromSeconds(30)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ACachedValueIsUsed_WhenOneIsThere()
    {
        MemoryDistributedCache cache = NewCache();
        await cache.SetStringAsync("health:vault", "Unreachable");
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.OK), cache: cache);

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(VaultHealthState.Unreachable);
        _requests.Should().BeEmpty();
    }

    [Fact]
    public async Task RedisDown_StillAsksVault()
    {
        IDistributedCache cache = Substitute.For<IDistributedCache>();
        cache.GetAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(new InvalidOperationException("redis down"));
        cache.SetAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<DistributedCacheEntryOptions>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("redis down"));
        VaultHealthProbe sut = CreateSut(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), cache: cache);

        VaultHealthState state = await sut.GetStateAsync();

        state.Should().Be(VaultHealthState.Sealed);
        _requests.Should().HaveCount(1);
    }

    [Theory]
    [InlineData(VaultHealthState.Ok, HealthStatus.Healthy)]
    [InlineData(VaultHealthState.NotConfigured, HealthStatus.Healthy)]
    [InlineData(VaultHealthState.Sealed, HealthStatus.Degraded)]
    [InlineData(VaultHealthState.NotInitialised, HealthStatus.Degraded)]
    [InlineData(VaultHealthState.Unhealthy, HealthStatus.Degraded)]
    [InlineData(VaultHealthState.Unreachable, HealthStatus.Degraded)]
    public async Task OnHealth_OnlyOkOrNoVaultIsHealthy_AndAnythingElseIsDegraded_NeverUnhealthy(
        VaultHealthState state, HealthStatus expected)
    {
        IVaultHealthProbe probe = Substitute.For<IVaultHealthProbe>();
        probe.GetStateAsync(Arg.Any<CancellationToken>()).Returns(state);
        VaultHealthCheck check = new(probe);

        HealthCheckResult result = await check.CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(expected);
    }

    private sealed class StubHandler(Func<HttpResponseMessage> respond, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool hasToken = request.Headers.Contains("X-Vault-Token");
            requests.Add($"{request.Method} {request.RequestUri} token={(hasToken ? "yes" : "no")}");
            return Task.FromResult(respond());
        }
    }
}
