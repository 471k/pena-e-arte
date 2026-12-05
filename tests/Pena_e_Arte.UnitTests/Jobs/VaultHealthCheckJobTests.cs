using System.Collections.Concurrent;
using System.Net;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;

namespace Pena_e_Arte.UnitTests.Jobs;

/// <summary>
/// C-8: the 5-minute Vault health probe logs one "VaultHealthCheckFailed" error line (the Grafana
/// alert's trigger) for any state other than healthy, and stays silent otherwise. With a token
/// configured it also checks the app's own token (expired → alert; under half its period left →
/// renewed) and its permissions on every POK key path: the studios' keys (data + metadata delete), the
/// platform merchant's key and the plans' webhook secrets (W1, added 5 Dec 2026).
/// </summary>
public class VaultHealthCheckJobTests
{
    private const string Token = "hvs.test-token-not-real";
    private const string ProbePath = "secret/data/studios/00000000-0000-0000-0000-000000000000/pok";
    private const string MetadataProbePath = "secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok";
    private const string PlatformKeyProbePath = "secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000";
    private const string PlanSecretProbePath = PlatformKeyProbePath + "/plans/00000000-0000-0000-0000-000000000000";

    private readonly CapturingLogger _logger = new();
    private readonly List<RecordedRequest> _requests = [];

    private VaultHealthCheckJob CreateSut(Func<HttpRequestMessage, HttpResponseMessage> respond, string address = "http://vault:8200", string token = "")
    {
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(VaultHealthCheckJob.HttpClientName)
            .Returns(_ => new HttpClient(new StubHandler(respond, _requests)));
        return new VaultHealthCheckJob(factory, Options.Create(new VaultOptions { Address = address, Token = token }), _logger);
    }

    private VaultHealthCheckJob CreateSut(Func<HttpResponseMessage> respond, string address = "http://vault:8200") =>
        CreateSut(_ => respond(), address);

    // A healthy Vault that answers the token endpoints like a real one; each part can be overridden.
    private static Func<HttpRequestMessage, HttpResponseMessage> Vault(
        HttpResponseMessage? lookup = null, HttpResponseMessage? renew = null, string[]? capabilities = null,
        string[]? metadataCapabilities = null, HttpResponseMessage? capabilitiesAnswer = null,
        string[]? platformKeyCapabilities = null, string[]? planSecretCapabilities = null) => request =>
        request.RequestUri!.AbsolutePath switch
        {
            "/v1/sys/health" => new HttpResponseMessage(HttpStatusCode.OK),
            "/v1/auth/token/lookup-self" => lookup ?? Lookup(ttl: 2_000_000, period: 2_592_000),
            "/v1/auth/token/renew-self" => renew ?? Json("""{"auth":{"lease_duration":2592000}}"""),
            "/v1/sys/capabilities-self" => capabilitiesAnswer
                ?? Capabilities(capabilities ?? ["create", "patch", "read", "update"], metadataCapabilities ?? ["delete"],
                    platformKeyCapabilities ?? ["read"], planSecretCapabilities ?? ["create", "patch", "read", "update"]),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

    private static HttpResponseMessage Lookup(long ttl, long period, bool renewable = true) =>
        Json($$$"""{"data":{"ttl":{{{ttl}}},"period":{{{period}}},"renewable":{{{(renewable ? "true" : "false")}}},"policies":["default","tattooos-app"]}}""");

    // Shaped like Vault's answer to a multi-path request: each path by name, at the top level and under "data".
    private static HttpResponseMessage Capabilities(string[] granted, string[] metadataGranted, string[] platformKeyGranted,
        string[] planSecretGranted)
    {
        static string Row(string path, string[] caps) => $"\"{path}\":[{string.Join(",", caps.Select(c => $"\"{c}\""))}]";
        string paths = string.Join(",",
            Row(ProbePath, granted), Row(MetadataProbePath, metadataGranted),
            Row(PlatformKeyProbePath, platformKeyGranted), Row(PlanSecretProbePath, planSecretGranted));
        return Json("{" + paths + ",\"data\":{" + paths + "}}");
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // Healthy used to log nothing; since 17 Nov every run writes one outcome line (architecture.md
    // "Jobs: one line per run"). Only the failure lines carry the VaultHealthCheckFailed alert marker.
    private void ShouldLogOnlyTheOkLine() =>
        _logger.Entries.Should().ContainSingle()
            .Which.Should().Be(new LogEntry(LogLevel.Information, OkLine));

    private const string OkLine = "VaultHealthCheckJob: Vault, the app's token and its POK-key permissions are ok";

    [Fact]
    public async Task Healthy_LogsOnlyTheOkLine()
    {
        await CreateSut(() => new HttpResponseMessage(HttpStatusCode.OK)).RunAsync();

        _requests.Should().ContainSingle().Which.PathAndQuery.Should().Be("/v1/sys/health?standbyok=true");
        ShouldLogOnlyTheOkLine();
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "sealed")]
    [InlineData(HttpStatusCode.NotImplemented, "not initialised")]
    [InlineData(HttpStatusCode.InternalServerError, "unhealthy")]
    public async Task NotHealthy_LogsOneErrorWithTheAlertMarker(HttpStatusCode status, string expectedState)
    {
        await CreateSut(() => new HttpResponseMessage(status)).RunAsync();

        LogEntry entry = _logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Message.Should().StartWith("VaultHealthCheckFailed: Vault is " + expectedState);
    }

    [Fact]
    public async Task Unreachable_LogsTheFailure()
    {
        await CreateSut(() => throw new HttpRequestException("connection refused")).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().Contain("VaultHealthCheckFailed: Vault is unreachable (HttpRequestException)");
    }

    [Fact]
    public async Task NoVaultConfigured_SkipsWithoutAnyCall()
    {
        await CreateSut(() => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), address: "").RunAsync();

        _requests.Should().BeEmpty();
        _logger.Entries.Should().ContainSingle()
            .Which.Should().Be(new LogEntry(LogLevel.Information, "VaultHealthCheckJob skipped: no Vault address configured"));
    }

    [Fact]
    public async Task ValidTokenWithFullPermissions_LogsOnlyTheOkLineAndDoesNotRenew()
    {
        await CreateSut(Vault(), token: Token).RunAsync();

        _requests.Select(r => r.Path).Should().Equal("/v1/sys/health", "/v1/auth/token/lookup-self", "/v1/sys/capabilities-self");
        _requests.Skip(1).Should().OnlyContain(r => r.TokenHeader == Token);
        _requests[2].Body.Should().Contain(ProbePath);
        ShouldLogOnlyTheOkLine();
    }

    [Fact]
    public async Task SealedVault_DoesNotCheckTheToken()
    {
        await CreateSut(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable), token: Token).RunAsync();

        _requests.Should().ContainSingle();
        _logger.Entries.Should().ContainSingle().Which.Message.Should().StartWith("VaultHealthCheckFailed: Vault is sealed");
    }

    [Fact]
    public async Task ExpiredToken_Alerts()
    {
        await CreateSut(Vault(lookup: new HttpResponseMessage(HttpStatusCode.Forbidden)), token: Token).RunAsync();

        LogEntry entry = _logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Message.Should().StartWith("VaultHealthCheckFailed: Vault is rejecting the app's token (invalid or expired) (HTTP 403)");
    }

    [Fact]
    public async Task LessThanHalfThePeriodLeft_RenewsTheToken()
    {
        await CreateSut(Vault(lookup: Lookup(ttl: 1_000_000, period: 2_592_000)), token: Token).RunAsync();

        _requests.Should().Contain(r => r.Path == "/v1/auth/token/renew-self" && r.Method == "POST" && r.TokenHeader == Token);
        _logger.Entries.Should().HaveCount(2);
        LogEntry entry = _logger.Entries.First();
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().StartWith("VaultTokenRenewed: the app's Vault token had 277 h left and was renewed for another 720 h");
        _logger.Entries.Last().Should().Be(new LogEntry(LogLevel.Information, OkLine));
    }

    [Fact]
    public async Task RenewalRefused_Alerts()
    {
        await CreateSut(
            Vault(lookup: Lookup(ttl: 1_000, period: 2_592_000), renew: new HttpResponseMessage(HttpStatusCode.Forbidden)),
            token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().StartWith("VaultHealthCheckFailed: Vault is refusing to renew the app's token (HTTP 403)");
    }

    [Fact]
    public async Task NonExpiringToken_IsNotRenewed()
    {
        // The local dev root token: ttl 0, no period, not renewable.
        await CreateSut(Vault(lookup: Lookup(ttl: 0, period: 0, renewable: false), capabilities: ["root"]), token: Token).RunAsync();

        _requests.Should().NotContain(r => r.Path == "/v1/auth/token/renew-self");
        ShouldLogOnlyTheOkLine();
    }

    [Fact]
    public async Task ReadOnlyPolicy_AlertsWithTheMissingPermissions()
    {
        await CreateSut(Vault(capabilities: ["read"]), token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().StartWith("VaultHealthCheckFailed: Vault is missing permissions on the POK keys (create, update, patch)");
    }

    [Fact]
    public async Task MissingMetadataDelete_AlertsAndSaysDisconnectFails()
    {
        // The 5 Dec 2026 prod policy: full rights on data/, nothing on metadata/. The check used to say "ok".
        await CreateSut(Vault(metadataCapabilities: ["deny"]), token: Token).RunAsync();

        LogEntry entry = _logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Message.Should().StartWith("VaultHealthCheckFailed: Vault is missing permissions on the POK keys (delete on the keys' metadata)");
        entry.Message.Should().Contain("Disconnect POK");
    }

    [Fact]
    public async Task MetadataPathMissingFromTheAnswer_CountsAsNoPermission()
    {
        string list = "\"create\",\"patch\",\"read\",\"update\"";
        HttpResponseMessage dataOnly = Json($$$"""{"capabilities":[{{{list}}}],"{{{ProbePath}}}":[{{{list}}}],"data":{"capabilities":[{{{list}}}],"{{{ProbePath}}}":[{{{list}}}]}}""");

        await CreateSut(Vault(capabilitiesAnswer: dataOnly), token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().Contain("(delete on the keys' metadata, ");
    }

    [Fact]
    public async Task RealVaultAnswerForTheOldProdPolicy_Alerts()
    {
        // Captured from Vault 1.18.5 (local dev Vault, 5 Dec 2026) for a token holding the pre-5-Dec prod policy
        // (data/studios/*: create, read, update, patch; nothing on metadata/). Keeps the fake's shape honest.
        HttpResponseMessage real = Json("""
            {"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["deny"],"lease_id":"","renewable":false,"lease_duration":0,"data":{"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["deny"]},"wrap_info":null,"warnings":null,"auth":null,"mount_type":"system"}
            """);

        await CreateSut(Vault(capabilitiesAnswer: real), token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().StartWith("VaultHealthCheckFailed: Vault is missing permissions on the POK keys (delete on the keys' metadata, ");
    }

    [Fact]
    public async Task RealVaultAnswerForThe5DecStudioOnlyPolicy_Alerts()
    {
        // Captured from Vault 1.18.5 (local dev Vault, 5 Dec 2026) for a token holding the policy prod got at 01:20 on
        // 5 Dec (the two studio rows only): both platform paths answer "deny".
        HttpResponseMessage real = Json("""
            {"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["delete"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000":["deny"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000/plans/00000000-0000-0000-0000-000000000000":["deny"],"lease_id":"","renewable":false,"lease_duration":0,"data":{"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000":["deny"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000/plans/00000000-0000-0000-0000-000000000000":["deny"],"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["delete"]},"wrap_info":null,"warnings":null,"auth":null,"mount_type":"system"}
            """);

        await CreateSut(Vault(capabilitiesAnswer: real), token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().StartWith("VaultHealthCheckFailed: Vault is missing permissions on the POK keys "
                + "(read on the platform POK key, read, create, update, patch on the plans' webhook secrets)");
    }

    [Fact]
    public async Task RealVaultAnswerForTheFullFourRowPolicy_IsOk()
    {
        // Same capture, for the four-row policy in the runbook (studio data, studio metadata delete, platform key read
        // via "+", plan secrets): proves the "+" row matches one merchant-id segment.
        HttpResponseMessage real = Json("""
            {"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["delete"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000":["read"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000/plans/00000000-0000-0000-0000-000000000000":["create","patch","read","update"],"lease_id":"","renewable":false,"lease_duration":0,"data":{"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000":["read"],"secret/data/platform/pok-merchants/00000000-0000-0000-0000-000000000000/plans/00000000-0000-0000-0000-000000000000":["create","patch","read","update"],"secret/data/studios/00000000-0000-0000-0000-000000000000/pok":["create","patch","read","update"],"secret/metadata/studios/00000000-0000-0000-0000-000000000000/pok":["delete"]},"wrap_info":null,"warnings":null,"auth":null,"mount_type":"system"}
            """);

        await CreateSut(Vault(capabilitiesAnswer: real), token: Token).RunAsync();

        ShouldLogOnlyTheOkLine();
    }

    [Fact]
    public async Task ThePermissionCheckAsksAboutEveryPokKeyPathInOneRequest()
    {
        await CreateSut(Vault(), token: Token).RunAsync();

        RecordedRequest check = _requests.Single(r => r.Path == "/v1/sys/capabilities-self");
        check.Body.Should().Contain(ProbePath).And.Contain(MetadataProbePath)
            .And.Contain(PlatformKeyProbePath).And.Contain(PlanSecretProbePath);
        ShouldLogOnlyTheOkLine();
    }

    [Fact]
    public async Task StudioRowsOnly_AlertsForThePlatformKeyAndThePlanSecrets()
    {
        // The prod policy after the 5 Dec 01:20 rewrite: both studio rows, the 3 Dec platform rows gone.
        await CreateSut(Vault(platformKeyCapabilities: ["deny"], planSecretCapabilities: ["deny"]), token: Token).RunAsync();

        LogEntry entry = _logger.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Error);
        entry.Message.Should().StartWith("VaultHealthCheckFailed: Vault is missing permissions on the POK keys "
            + "(read on the platform POK key, read, create, update, patch on the plans' webhook secrets)");
        entry.Message.Should().Contain("POK subscription billing");
    }

    [Fact]
    public async Task ReadOnlyPlanSecrets_AlertsForTheWritesProvisioningNeeds()
    {
        await CreateSut(Vault(planSecretCapabilities: ["read"]), token: Token).RunAsync();

        _logger.Entries.Should().ContainSingle()
            .Which.Message.Should().Contain("(create, update, patch on the plans' webhook secrets)");
    }

    [Fact]
    public async Task RootOnThePlatformPaths_CountsAsGranted()
    {
        await CreateSut(Vault(platformKeyCapabilities: ["root"], planSecretCapabilities: ["root"]), token: Token).RunAsync();

        ShouldLogOnlyTheOkLine();
    }

    [Fact]
    public void ThePlatformProbePaths_FollowTheConfiguredCredentialsPrefix()
    {
        string prefix = new PokSubscriptionOptions().CredentialsPathPrefix.TrimEnd('/');

        VaultHealthCheckJob.PlatformKeyProbePath.Should().StartWith(prefix + "/")
            .And.Subject.Split('/').Length.Should().Be(prefix.Split('/').Length + 1, "one merchant-id segment (policy row \"+\")");
        VaultHealthCheckJob.PlanSecretProbePath.Should().StartWith(VaultHealthCheckJob.PlatformKeyProbePath + "/plans/");
    }

    [Fact]
    public async Task NoLogLineEverContainsTheToken()
    {
        await CreateSut(Vault(lookup: Lookup(ttl: 10, period: 2_592_000), capabilities: ["deny"]), token: Token).RunAsync();

        _logger.Entries.Should().NotBeEmpty();
        _logger.Entries.Should().OnlyContain(e => !e.Message.Contains(Token));
    }

    private sealed record RecordedRequest(string Method, string Path, string PathAndQuery, string? TokenHeader, string Body);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond, List<RecordedRequest> requests) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            string? token = request.Headers.TryGetValues("X-Vault-Token", out IEnumerable<string>? values) ? values.Single() : null;
            requests.Add(new RecordedRequest(request.Method.Method, request.RequestUri!.AbsolutePath, request.RequestUri.PathAndQuery, token, body));
            return respond(request);
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message);

    private sealed class CapturingLogger : ILogger<VaultHealthCheckJob>
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Enqueue(new LogEntry(logLevel, formatter(state, exception)));
    }
}
