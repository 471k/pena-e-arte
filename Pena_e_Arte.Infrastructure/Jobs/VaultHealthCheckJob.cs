using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Every 5 minutes, checks that the app can really use Vault (go-live blocker C-8). Production Vault
/// is single-node and manually unsealed (ADR-0002): after any pod restart it re-seals, and every POK
/// card payment fails with 503 until someone unseals it. Without this check a broken Vault would go
/// unnoticed until a client tried to pay. A failure logs one "VaultHealthCheckFailed" line; the
/// Grafana rule vault-unavailable (grafana-alerting-configmap.yaml) emails ops@ on it. What to do
/// then: docs/infra/vault-self-hosted-runbook.md.
///
/// Three checks, in order:
/// 1. Vault itself: the unauthenticated health endpoint (sealed, not initialised, unreachable).
/// 2. The app's own token: a periodic token expires when nobody renews it within its period — the
///    production token did exactly that in October 2026 while the health endpoint still said "ok".
///    Here it is looked up, and renewed once less than half of its period is left.
/// 3. The token's permissions on every POK key path the app uses, asked in one capabilities-self
///    request (nothing is written):
///    - the studios' POK keys: connecting POK writes them (KV v2 patch, or create on a first connect),
///      every payment reads them, and "Disconnect POK" removes them with a metadata delete (a different
///      path: the 5 Dec 2026 prod disconnect left a studio's keys behind because the policy covered
///      data/ only, and this check, which asked about data/ only, stayed green);
///    - TattooOS's own POK subscription billing (W1): the platform merchant's key, read for every POK
///      login (checkout, provisioning, the hourly reconciliation), and each plan's webhook secret,
///      written by provisioning and read by every subscription webhook. Added 5 Dec 2026, after a policy
///      rewrite for the first point dropped these rows while this check stayed green.
/// Environments without Vault (staging: no Vault Address) skip the check.
/// </summary>
public class VaultHealthCheckJob(
    IHttpClientFactory httpClientFactory,
    IOptions<VaultOptions> options,
    ILogger<VaultHealthCheckJob> logger)
{
    public const string HttpClientName = "VaultHealth";

    // Same path shape as ConnectPokAccountCommand's studios/{studioId}/pok, for a studio that
    // doesn't exist — the policy is matched on the path, so any studio id answers the same.
    internal const string ProbeSecretPath = "studios/00000000-0000-0000-0000-000000000000/pok";

    // On {mount}/data/...: read: every payment; patch: re-connect; create + update: a studio's first connect.
    internal static readonly string[] RequiredCapabilities = ["read", "create", "update", "patch"];

    // On {mount}/metadata/...: delete: "Disconnect POK" (VaultSecretsProvider.DeleteSecretAsync removes every version).
    internal static readonly string[] RequiredMetadataCapabilities = ["delete"];

    // PokSubscriptionClient reads "{CredentialsPathPrefix}/{merchantId}" (PokSubscriptionOptions; a unit test pins the
    // prefix to its default). A merchant that doesn't exist answers the same, as above.
    internal const string PlatformKeyProbePath = "platform/pok-merchants/00000000-0000-0000-0000-000000000000";

    // ProvisionPokPlansCommand writes "{prefix}/{merchantId}/plans/{pokPlanId}"; the subscription webhook reads it.
    internal const string PlanSecretProbePath = PlatformKeyProbePath + "/plans/00000000-0000-0000-0000-000000000000";

    // On {mount}/data/{PlatformKeyProbePath}: read only (Phi stores the key with the root token).
    internal static readonly string[] RequiredPlatformKeyCapabilities = ["read"];

    // On {mount}/data/{PlanSecretProbePath}: the same four as a studio key (SetSecretAsync patches, or creates).
    internal static readonly string[] RequiredPlanSecretCapabilities = ["read", "create", "update", "patch"];

    public async Task RunAsync(CancellationToken ct = default)
    {
        VaultOptions opts = options.Value;
        if (string.IsNullOrWhiteSpace(opts.Address))
        {
            logger.LogInformation("VaultHealthCheckJob skipped: no Vault address configured");
            return;
        }

        string baseUrl = opts.Address.TrimEnd('/');
        HttpClient http = httpClientFactory.CreateClient(HttpClientName);
        (string state, int? statusCode) result;
        try
        {
            result = await CheckServerAsync(http, baseUrl, ct);
            if (result.state == "ok" && !string.IsNullOrWhiteSpace(opts.Token))
            {
                result = await CheckTokenAsync(http, baseUrl, opts, ct);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Includes an HttpClient timeout (a TaskCanceledException the caller didn't ask for).
            result = ($"unreachable ({ex.GetType().Name})", null);
        }

        if (result.state == "ok")
        {
            logger.LogInformation("VaultHealthCheckJob: Vault, the app's token and its POK-key permissions are ok");
            return;
        }

        logger.LogError(
            "VaultHealthCheckFailed: Vault is {VaultState} (HTTP {VaultStatusCode}); POK card payments (or, for a missing delete, Disconnect POK; for the platform key or plan secrets, POK subscription billing) fail until it is fixed — see docs/infra/vault-self-hosted-runbook.md.",
            result.state, result.statusCode);
    }

    private static async Task<(string, int?)> CheckServerAsync(HttpClient http, string baseUrl, CancellationToken ct)
    {
        // standbyok: a standby node isn't an outage. Vault answers 200 unsealed+active,
        // 503 sealed, 501 not initialised — all without a token.
        using HttpResponseMessage response = await http.GetAsync($"{baseUrl}/v1/sys/health?standbyok=true", ct);
        string state = response.StatusCode switch
        {
            HttpStatusCode.OK => "ok",
            HttpStatusCode.ServiceUnavailable => "sealed",
            HttpStatusCode.NotImplemented => "not initialised",
            _ => "unhealthy",
        };
        return (state, (int)response.StatusCode);
    }

    private async Task<(string, int?)> CheckTokenAsync(HttpClient http, string baseUrl, VaultOptions opts, CancellationToken ct)
    {
        using (HttpRequestMessage lookup = TokenRequest(HttpMethod.Get, $"{baseUrl}/v1/auth/token/lookup-self", opts.Token))
        using (HttpResponseMessage response = await http.SendAsync(lookup, ct))
        {
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return ("rejecting the app's token (invalid or expired)", (int)response.StatusCode);
            }
            if (!response.IsSuccessStatusCode)
            {
                return ("not answering the token lookup", (int)response.StatusCode);
            }

            using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            JsonElement data = body.RootElement.GetProperty("data");
            long ttl = data.TryGetProperty("ttl", out JsonElement t) ? t.GetInt64() : 0;
            long period = data.TryGetProperty("period", out JsonElement p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0;
            bool renewable = data.TryGetProperty("renewable", out JsonElement r) && r.ValueKind == JsonValueKind.True;

            // ttl 0 = a token that never expires (the local dev root token): nothing to renew.
            if (renewable && period > 0 && ttl > 0 && ttl < period / 2)
            {
                using HttpRequestMessage renew = TokenRequest(HttpMethod.Post, $"{baseUrl}/v1/auth/token/renew-self", opts.Token);
                renew.Content = JsonContent.Create(new { });
                using HttpResponseMessage renewed = await http.SendAsync(renew, ct);
                if (!renewed.IsSuccessStatusCode)
                {
                    return ("refusing to renew the app's token", (int)renewed.StatusCode);
                }
                logger.LogInformation(
                    "VaultTokenRenewed: the app's Vault token had {TtlHoursLeft} h left and was renewed for another {PeriodHours} h.",
                    ttl / 3600, period / 3600);
            }
        }

        string dataPath = $"{opts.MountPoint}/data/{ProbeSecretPath}";
        string metadataPath = $"{opts.MountPoint}/metadata/{ProbeSecretPath}";
        string platformKeyPath = $"{opts.MountPoint}/data/{PlatformKeyProbePath}";
        string planSecretPath = $"{opts.MountPoint}/data/{PlanSecretProbePath}";
        using HttpRequestMessage capabilities = TokenRequest(HttpMethod.Post, $"{baseUrl}/v1/sys/capabilities-self", opts.Token);
        capabilities.Content = JsonContent.Create(new { paths = new[] { dataPath, metadataPath, platformKeyPath, planSecretPath } });
        using HttpResponseMessage answer = await http.SendAsync(capabilities, ct);
        if (!answer.IsSuccessStatusCode)
        {
            return ("not answering the permission check", (int)answer.StatusCode);
        }

        using JsonDocument caps = await JsonDocument.ParseAsync(await answer.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        HashSet<string> dataGranted = Granted(caps.RootElement, dataPath);
        HashSet<string> metadataGranted = Granted(caps.RootElement, metadataPath);

        List<string> missing = [];
        if (!dataGranted.Contains("root"))
            missing.AddRange(RequiredCapabilities.Where(c => !dataGranted.Contains(c)));
        if (!metadataGranted.Contains("root"))
            missing.AddRange(RequiredMetadataCapabilities.Where(c => !metadataGranted.Contains(c)).Select(c => $"{c} on the keys' metadata"));
        missing.AddRange(Missing(Granted(caps.RootElement, platformKeyPath), RequiredPlatformKeyCapabilities, "the platform POK key"));
        missing.AddRange(Missing(Granted(caps.RootElement, planSecretPath), RequiredPlanSecretCapabilities, "the plans' webhook secrets"));
        return missing.Count == 0
            ? ("ok", null)
            : ($"missing permissions on the POK keys ({string.Join(", ", missing)})", null);
    }

    // One item per missing group, e.g. "read on the platform POK key"; nothing when the token has them all (or root).
    private static IEnumerable<string> Missing(HashSet<string> granted, string[] required, string what)
    {
        if (granted.Contains("root")) yield break;
        string[] lacking = required.Where(c => !granted.Contains(c)).ToArray();
        if (lacking.Length > 0) yield return $"{string.Join(", ", lacking)} on {what}";
    }

    // Vault answers each asked path by name, at the top level and under "data". A path missing from the answer
    // grants nothing. (The bare top-level "capabilities" key covers only a single-path request, so it is not read.)
    private static HashSet<string> Granted(JsonElement root, string path)
    {
        bool found = root.TryGetProperty(path, out JsonElement list)
            || (root.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object
                && d.TryGetProperty(path, out list));
        return found && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(c => c.GetString() ?? "").ToHashSet()
            : [];
    }

    private static HttpRequestMessage TokenRequest(HttpMethod method, string url, string token)
    {
        HttpRequestMessage request = new(method, url);
        request.Headers.Add("X-Vault-Token", token);
        return request;
    }
}
