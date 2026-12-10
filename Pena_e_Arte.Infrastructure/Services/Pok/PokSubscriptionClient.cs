using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services.Pok;

/// <summary>
/// POK's Subscriptions API for TattooOS's own billing (W1). Runs as a PLATFORM merchant, never a studio's:
/// that is why it does not reuse <see cref="PokAuthClient"/>, whose credential lookup is per studio and sits
/// on the card-deposit money path. The token cache follows the same Redis, fail-open convention under its own
/// key namespace. Endpoints and shapes: POK docs, Subscriptions, lastUpdated 2026-11-25 (copy in
/// claude-shared\POK-Subscriptions-API-Integration-Guide\pok-docs-2026-11-25).
///
/// Logging: operation, HTTP status and POK's serverStatusCode only. Never a response body, never the merchant
/// id or keys (CLAUDE.md rules 3 and 4).
/// </summary>
public sealed class PokSubscriptionClient(
    ISecretsProvider secrets,
    IOptions<PokOptions> pokOptions,
    IOptions<PokSubscriptionOptions> options,
    IHttpClientFactory httpClientFactory,
    IConnectionMultiplexer redis,
    TimeProvider clock,
    ILogger<PokSubscriptionClient> logger) : IPokSubscriptionClient
{
    private readonly string _baseUrl = pokOptions.Value.BaseUrl.TrimEnd('/');
    private readonly PokSubscriptionOptions _options = options.Value;

    public string? ActiveMerchantId =>
        string.IsNullOrWhiteSpace(_options.ActiveMerchantId) ? null : _options.ActiveMerchantId.Trim();

    public string Environment =>
        _baseUrl.Contains("staging", StringComparison.OrdinalIgnoreCase) ? "staging" : "production";

    public async Task<PokCreatedPlan> CreatePlanAsync(string merchantId, PokPlanSpec spec, CancellationToken ct)
    {
        object body = new
        {
            name = spec.Name,
            description = spec.Description,
            amount = spec.Amount,
            currencyCode = spec.Currency,
            frequency = spec.Frequency,
            trialDays = (int?)null, // TattooOS runs its own trial (W1); POK's would start at subscription creation
            totalCycles = spec.TotalCycles,
            webhookUrl = spec.WebhookUrl,
            redirectUrl = spec.RedirectUrl,
            failRedirectUrl = spec.FailRedirectUrl
        };
        JsonElement data = await SendAsync(merchantId, HttpMethod.Post, "subscription-plans", body, "create-plan", ct);
        JsonElement plan = Required(data, "subscriptionPlan");
        return new PokCreatedPlan(RequiredString(plan, "id"), RequiredString(plan, "webhookSecret"));
    }

    /// <summary>Page size for the plan list, and a cap on pages read: a merchant has a few dozen plans, so the cap
    /// only stops a list that never ends (a countData that keeps growing) from looping.</summary>
    internal const int PlanListPageSize = 100;
    internal const int PlanListMaxPages = 20;

    public async Task<IReadOnlyList<PokPlanInfo>> ListActivePlansAsync(string merchantId, CancellationToken ct)
    {
        List<PokPlanInfo> plans = [];
        for (int page = 1; page <= PlanListMaxPages; page++)
        {
            JsonElement data = await SendAsync(merchantId, HttpMethod.Get,
                $"subscription-plans?page={page}&pageSize={PlanListPageSize}&isActive=true", null, "list-plans", ct);

            if (data.TryGetProperty("subscriptionPlans", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement p in list.EnumerateArray())
                    plans.Add(ReadPlan(p));
            }

            int pageCount = data.TryGetProperty("countData", out JsonElement count)
                            && count.TryGetProperty("pageCount", out JsonElement pc) && pc.TryGetInt32(out int n) ? n : 1;
            if (page >= pageCount)
                return plans;
        }

        logger.LogWarning("POK subscriptions {Operation}: stopped after {MaxPages} pages", "list-plans", PlanListMaxPages);
        return plans;
    }

    internal static PokPlanInfo ReadPlan(JsonElement p) => new(
        RequiredString(p, "id"),
        OptionalString(p, "name") ?? string.Empty,
        OptionalDecimal(p, "amount") ?? 0m,
        OptionalString(p, "currencyCode") ?? string.Empty,
        OptionalString(p, "frequency") ?? string.Empty,
        p.TryGetProperty("totalCycles", out JsonElement tc) && tc.ValueKind == JsonValueKind.Number && tc.TryGetInt32(out int cycles)
            ? cycles
            : null,
        // A plan without the flag is taken as active: the list is asked for active plans only.
        !(p.TryGetProperty("isActive", out JsonElement active) && active.ValueKind == JsonValueKind.False),
        p.TryGetProperty("hasSubscriptions", out JsonElement hs) && hs.ValueKind == JsonValueKind.True,
        OptionalString(p, "webhookUrl"),
        OptionalDate(p, "createdAt"));

    // The answer's body isn't needed (and may be empty when POK deletes a plan that never had a subscription).
    public async Task ArchivePlanAsync(string merchantId, string pokPlanId, CancellationToken ct) =>
        await SendCoreAsync(merchantId, HttpMethod.Patch, $"subscription-plans/{Escape(pokPlanId)}/archive", new { },
            "archive-plan", allow404: false, ct);

    public async Task<string> RotatePlanWebhookSecretAsync(string merchantId, string pokPlanId, CancellationToken ct)
    {
        JsonElement data = await SendAsync(
            merchantId, HttpMethod.Post, $"subscription-plans/{Escape(pokPlanId)}/rotate-webhook-secret", new { }, "rotate-secret", ct);
        return RequiredString(Required(data, "subscriptionPlan"), "webhookSecret");
    }

    public async Task<PokDunningPolicy> GetDunningPolicyAsync(string merchantId, CancellationToken ct)
    {
        JsonElement data = await SendAsync(merchantId, HttpMethod.Get, "subscription-dunning-policy", null, "get-dunning", ct);
        return ReadDunningPolicy(Required(data, "subscriptionDunningPolicy"));
    }

    public async Task<PokDunningPolicy> SetDunningPolicyAsync(
        string merchantId, string name, IReadOnlyList<int> retryIntervalsDays, string terminalState, CancellationToken ct)
    {
        object body = new { name, retryIntervalsDays, terminalState };
        JsonElement data = await SendAsync(merchantId, HttpMethod.Put, "subscription-dunning-policy", body, "set-dunning", ct);
        return ReadDunningPolicy(Required(data, "subscriptionDunningPolicy"));
    }

    public async Task<PokSubscriptionInfo> CreateSubscriptionAsync(
        string merchantId, string pokPlanId, string externalCustomerId, int expiresAfterMinutes, CancellationToken ct)
    {
        object body = new { planId = pokPlanId, externalCustomerId, expiresAfterMinutes };
        JsonElement data = await SendAsync(merchantId, HttpMethod.Post, "subscriptions", body, "create-subscription", ct);
        return ReadSubscription(Required(data, "subscription"), topLevelConfirmUrl: null);
    }

    public async Task<PokSubscriptionInfo?> GetSubscriptionAsync(string merchantId, string pokSubscriptionId, CancellationToken ct)
    {
        JsonElement? data = await SendOrNullOn404Async(
            merchantId, HttpMethod.Get, $"subscriptions/{Escape(pokSubscriptionId)}", null, "get-subscription", ct);
        return data is null ? null : ReadSubscription(Required(data.Value, "subscription"), topLevelConfirmUrl: null);
    }

    public async Task<PokSubscriptionInfo> CancelSubscriptionAsync(
        string merchantId, string pokSubscriptionId, bool atPeriodEnd, CancellationToken ct)
    {
        JsonElement data = await SendAsync(merchantId, HttpMethod.Post,
            $"subscriptions/{Escape(pokSubscriptionId)}/cancel", new { atPeriodEnd }, "cancel-subscription", ct);
        return ReadSubscription(Required(data, "subscription"), topLevelConfirmUrl: null);
    }

    // POK's serverStatusCode values for confirm-with-card (docs, Subscriptions, 25 Nov 2026).
    private const long CardOfAnotherMerchant = 99553403;
    private const long NoLongerPending = 99553409;
    private const string ConfirmWithCard = "confirm-with-card";

    public async Task<PokSavedCardResult> ConfirmWithSavedCardAsync(
        string merchantId, string pokSubscriptionId, string cardSourceSubscriptionId, string externalCustomerId,
        CancellationToken ct)
    {
        // 1. The card, read from the source subscription now. Anything that goes wrong here happens before POK is
        // asked to charge, so it is "no card", never "unknown".
        string? cardId;
        try
        {
            JsonElement? source = await SendOrNullOn404Async(
                merchantId, HttpMethod.Get, $"subscriptions/{Escape(cardSourceSubscriptionId)}", null, "get-card-source", ct);
            cardId = source is { } data ? ReadSavedCardId(Required(data, "subscription"), externalCustomerId) : null;
        }
        catch (Exception ex) when (IsPokFailure(ex, ct))
        {
            logger.LogWarning("POK subscriptions {Operation}: the saved card could not be read ({ErrorType}); POK was not asked to charge",
                ConfirmWithCard, ex.GetType().Name);
            return new PokSavedCardResult(PokSavedCardOutcome.CardUnavailable, null);
        }

        if (cardId is null)
        {
            logger.LogWarning("POK subscriptions {Operation}: no usable saved card on the source subscription; POK was not asked to charge",
                ConfirmWithCard);
            return new PokSavedCardResult(PokSavedCardOutcome.CardUnavailable, null);
        }

        // 2. The charge. From here on a missing answer does not mean "not charged".
        JsonElement? answer;
        try
        {
            answer = await SendCoreAsync(merchantId, HttpMethod.Post,
                $"subscriptions/{Escape(pokSubscriptionId)}/confirm-with-card", new { cardId }, ConfirmWithCard, allow404: false, ct);
        }
        catch (PokSubscriptionRequestRejectedException rejected)
        {
            return new PokSavedCardResult(
                ClassifyRefusal(rejected.HttpStatus, rejected.ServerStatusCode), null, rejected.HttpStatus, rejected.ServerStatusCode);
        }
        catch (Exception ex) when (IsPokFailure(ex, ct))
        {
            logger.LogError("POK subscriptions {Operation}: no clear answer ({ErrorType}); the charge may have happened",
                ConfirmWithCard, ex.GetType().Name);
            return new PokSavedCardResult(PokSavedCardOutcome.Unknown, null);
        }

        // 3. Only "active" with a "succeeded" charge counts. Any other 2xx is unclear and the caller reads the state.
        try
        {
            if (answer is { } body)
            {
                PokSubscriptionInfo subscription = ReadSubscription(Required(body, "subscription"), topLevelConfirmUrl: null);
                string? chargeStatus = body.TryGetProperty("charge", out JsonElement charge) ? OptionalString(charge, "status") : null;
                bool charged = subscription.Status == "active"
                    && string.Equals(chargeStatus, "succeeded", StringComparison.OrdinalIgnoreCase);
                if (!charged)
                    logger.LogWarning("POK subscriptions {Operation}: HTTP 2xx but not active with a succeeded charge (status {PokStatus}, charge {ChargeStatus})",
                        ConfirmWithCard, subscription.Status, chargeStatus);
                return new PokSavedCardResult(charged ? PokSavedCardOutcome.Charged : PokSavedCardOutcome.Unknown, subscription);
            }
        }
        catch (ServiceUnavailableException)
        {
            // An answer without the expected fields: fall through to "unknown".
        }

        logger.LogError("POK subscriptions {Operation}: HTTP 2xx with an unexpected body; the charge may have happened", ConfirmWithCard);
        return new PokSavedCardResult(PokSavedCardOutcome.Unknown, null);
    }

    /// <summary>The saved card of a subscription, or null when it has none or is not this customer's (logged, no ids).</summary>
    private string? ReadSavedCardId(JsonElement subscription, string externalCustomerId)
    {
        string? owner = subscription.TryGetProperty("customer", out JsonElement customer)
            ? OptionalString(customer, "externalCustomerId")
            : null;
        if (!string.Equals(owner, externalCustomerId, StringComparison.OrdinalIgnoreCase))
        {
            // POK would accept this card for any customer of the merchant, so this check is ours to make.
            logger.LogError("POK subscriptions {Operation}: the source subscription is not this customer's; refused", ConfirmWithCard);
            return null;
        }

        string? cardId = OptionalString(subscription, "creditDebitCardId");
        return string.IsNullOrWhiteSpace(cardId) ? null : cardId;
    }

    /// <summary>A 4xx on confirm-with-card. 404 and "another merchant's card": no card. 409 (another confirmation is
    /// running) and "no longer pending" (also POK's answer to a repeat after a success): unclear. Anything else (the bank
    /// declined, the card needs 3-D Secure, the checkout expired): refused, nothing charged.</summary>
    internal static PokSavedCardOutcome ClassifyRefusal(int httpStatus, long? serverStatusCode) =>
        httpStatus == (int)HttpStatusCode.NotFound || serverStatusCode == CardOfAnotherMerchant ? PokSavedCardOutcome.CardUnavailable
        : httpStatus == (int)HttpStatusCode.Conflict || serverStatusCode == NoLongerPending ? PokSavedCardOutcome.Unknown
        : PokSavedCardOutcome.Declined;

    /// <summary>POK or the network failed (a timeout included), as opposed to the caller cancelling.</summary>
    private static bool IsPokFailure(Exception ex, CancellationToken ct) =>
        ex is ServiceUnavailableException or HttpRequestException or JsonException
        || (ex is OperationCanceledException && !ct.IsCancellationRequested);

    public async Task<PokSubscriptionInfo> StartCardUpdateAsync(
        string merchantId, string pokSubscriptionId, int expiresAfterMinutes, CancellationToken ct)
    {
        JsonElement data = await SendAsync(merchantId, HttpMethod.Post,
            $"subscriptions/{Escape(pokSubscriptionId)}/update-card", new { expiresAfterMinutes }, "update-card", ct);
        // update-card answers the create-subscription shape plus a top-level confirmUrl (docs 25 Nov 2026).
        string? confirmUrl = OptionalString(data, "confirmUrl");
        return ReadSubscription(Required(data, "subscription"), confirmUrl);
    }

    public async Task<PokRetryChargeResult> RetryChargeAsync(string merchantId, string pokSubscriptionId, CancellationToken ct)
    {
        JsonElement data = await SendAsync(merchantId, HttpMethod.Post,
            $"subscriptions/{Escape(pokSubscriptionId)}/retry-charge", null, "retry-charge", ct);
        bool charged = data.TryGetProperty("charged", out JsonElement c) && c.ValueKind == JsonValueKind.True;
        return new PokRetryChargeResult(
            ReadSubscription(Required(data, "subscription"), topLevelConfirmUrl: null), charged, OptionalString(data, "failureReason"));
    }

    public async Task<PokSubscriptionEventPage> ListEventsAsync(
        string merchantId, DateTime dateFrom, int page, int pageSize, CancellationToken ct)
    {
        string from = Uri.EscapeDataString(DateTime.SpecifyKind(dateFrom, DateTimeKind.Utc).ToString("o", CultureInfo.InvariantCulture));
        JsonElement data = await SendAsync(merchantId, HttpMethod.Get,
            $"subscription-events?page={page}&pageSize={pageSize}&dateFrom={from}", null, "list-events", ct);

        List<PokSubscriptionEventRecord> events = [];
        if (data.TryGetProperty("subscriptionEvents", out JsonElement list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement e in list.EnumerateArray())
            {
                // Listed events carry "payload" where the webhook body carries "data" (docs 25 Nov 2026).
                JsonElement payload = e.TryGetProperty("payload", out JsonElement p) ? p : default;
                JsonElement sub = payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("subscription", out JsonElement s)
                    ? s : default;
                events.Add(new PokSubscriptionEventRecord(
                    RequiredString(e, "id"),
                    RequiredString(e, "type"),
                    OptionalDate(e, "createdAt") ?? clock.GetUtcNow().UtcDateTime,
                    sub.ValueKind == JsonValueKind.Object ? OptionalString(sub, "id") ?? string.Empty : string.Empty,
                    sub.ValueKind == JsonValueKind.Object ? OptionalString(sub, "planId") : null,
                    sub.ValueKind == JsonValueKind.Object ? OptionalString(sub, "status") : null,
                    payload.ValueKind == JsonValueKind.Undefined ? "{}" : payload.GetRawText()));
            }
        }

        int pageCount = data.TryGetProperty("countData", out JsonElement count)
                        && count.TryGetProperty("pageCount", out JsonElement pc) && pc.TryGetInt32(out int n) ? n : 1;
        return new PokSubscriptionEventPage(events, pageCount);
    }

    // --- Transport -------------------------------------------------------------------------------

    private async Task<JsonElement> SendAsync(
        string merchantId, HttpMethod method, string relativePath, object? body, string operation, CancellationToken ct) =>
        await SendCoreAsync(merchantId, method, relativePath, body, operation, allow404: false, ct)
        ?? throw new ServiceUnavailableException("POK returned an empty response.");

    private Task<JsonElement?> SendOrNullOn404Async(
        string merchantId, HttpMethod method, string relativePath, object? body, string operation, CancellationToken ct) =>
        SendCoreAsync(merchantId, method, relativePath, body, operation, allow404: true, ct);

    private async Task<JsonElement?> SendCoreAsync(
        string merchantId, HttpMethod method, string relativePath, object? body, string operation, bool allow404, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(merchantId))
            throw new ServiceUnavailableException("POK subscriptions are not set up in this environment.");

        HttpClient http = httpClientFactory.CreateClient("Pok");
        string url = $"{_baseUrl}/merchants/{Escape(merchantId)}/{relativePath}";

        for (int attempt = 1; ; attempt++)
        {
            string token = await GetAccessTokenAsync(merchantId, forceRefresh: attempt > 1, ct);
            using HttpRequestMessage req = new(method, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            req.Headers.Add("locale", "en");
            if (body is not null)
                req.Content = JsonContent.Create(body);

            using HttpResponseMessage response = await http.SendAsync(req, ct);

            // An expired or revoked token: drop it and log in once more.
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 1)
                continue;

            if (allow404 && response.StatusCode == HttpStatusCode.NotFound)
                return null;

            if (!response.IsSuccessStatusCode)
                throw await RejectAsync(response, operation, ct);

            using JsonDocument doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            return doc.RootElement.TryGetProperty("data", out JsonElement data) ? data.Clone() : null;
        }
    }

    private async Task<Exception> RejectAsync(HttpResponseMessage response, string operation, CancellationToken ct)
    {
        long? serverStatusCode = null;
        try
        {
            using JsonDocument doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("serverStatusCode", out JsonElement code) && code.TryGetInt64(out long c))
                serverStatusCode = c;
        }
        catch (JsonException)
        {
            // Not JSON (a proxy error page): status only.
        }

        int status = (int)response.StatusCode;
        if (status >= 500 || status == 401)
        {
            logger.LogError("POK subscriptions {Operation} failed: HTTP {StatusCode}", operation, status);
            return new ServiceUnavailableException($"POK request failed ({status}).");
        }

        logger.LogWarning("POK subscriptions {Operation} refused: HTTP {StatusCode}, server code {ServerStatusCode}",
            operation, status, serverStatusCode);
        return new PokSubscriptionRequestRejectedException(status, serverStatusCode);
    }

    // --- Credentials and token -------------------------------------------------------------------

    private async Task<string> GetAccessTokenAsync(string merchantId, bool forceRefresh, CancellationToken ct)
    {
        IDatabase cache = redis.GetDatabase();
        string cacheKey = $"pok:platform-token:{merchantId}";

        if (!forceRefresh)
        {
            string? cached = await TryRedisGetAsync(cache, cacheKey);
            if (cached is not null)
                return cached;
        }

        (string keyId, string keySecret) = await ResolveCredentialsAsync(merchantId, ct);
        (string token, TimeSpan ttl) = await LoginAsync(keyId, keySecret, ct);
        // Refresh a minute early so a request never carries a token that expires mid-flight (POK: 8 h tokens).
        TimeSpan cacheTtl = ttl > TimeSpan.FromSeconds(90) ? ttl - TimeSpan.FromSeconds(60) : ttl;
        await TryRedisSetAsync(cache, cacheKey, token, cacheTtl);
        return token;
    }

    private async Task<(string KeyId, string KeySecret)> ResolveCredentialsAsync(string merchantId, CancellationToken ct)
    {
        string path = $"{_options.CredentialsPathPrefix.TrimEnd('/')}/{merchantId}";
        try
        {
            string keyId = await secrets.GetSecretAsync($"{path}:keyId", ct);
            string keySecret = await secrets.GetSecretAsync($"{path}:keySecret", ct);
            return (keyId, keySecret);
        }
        catch (SecretNotFoundException)
        {
            logger.LogError("POK subscriptions: no platform API key stored for the configured merchant");
            throw new ServiceUnavailableException("POK subscriptions are not set up in this environment.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not ServiceUnavailableException)
        {
            logger.LogError("POK subscriptions: secrets store unavailable ({ErrorType})", (ex.InnerException ?? ex).GetType().Name);
            throw new ServiceUnavailableException("Billing is temporarily unavailable. Please try again later.");
        }
    }

    private async Task<(string Token, TimeSpan Ttl)> LoginAsync(string keyId, string keySecret, CancellationToken ct)
    {
        HttpClient http = httpClientFactory.CreateClient("Pok");
        using HttpRequestMessage req = new(HttpMethod.Post, $"{_baseUrl}/auth/sdk/login")
        {
            Content = JsonContent.Create(new { keyId, keySecret })
        };
        using HttpResponseMessage response = await http.SendAsync(req, ct);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogError("POK subscriptions login failed: HTTP {StatusCode}", (int)response.StatusCode);
            throw new ServiceUnavailableException($"POK login failed ({(int)response.StatusCode}).");
        }

        using JsonDocument doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        JsonElement data = Required(doc.RootElement, "data");
        string token = RequiredString(data, "accessToken");
        // expiresAt is the unambiguous field (expiresIn is a millisecond string in the 25 Nov docs, seconds elsewhere).
        DateTime? expiresAt = OptionalDate(data, "expiresAt");
        DateTime now = clock.GetUtcNow().UtcDateTime;
        TimeSpan ttl = expiresAt is { } at && at > now ? at - now : TimeSpan.FromMinutes(10);
        return (token, ttl);
    }

    private static async Task<string?> TryRedisGetAsync(IDatabase cache, string key)
    {
        try { return await cache.StringGetAsync(key); }
        catch (RedisConnectionException) { return null; }
    }

    private static async Task TryRedisSetAsync(IDatabase cache, string key, string value, TimeSpan ttl)
    {
        try { await cache.StringSetAsync(key, value, ttl); }
        catch (RedisConnectionException) { /* best effort: a miss means one more login */ }
    }

    // --- JSON reading ----------------------------------------------------------------------------

    internal static PokSubscriptionInfo ReadSubscription(JsonElement s, string? topLevelConfirmUrl)
    {
        string? confirmUrl = topLevelConfirmUrl;
        if (confirmUrl is null && s.TryGetProperty("_self", out JsonElement self) && self.ValueKind == JsonValueKind.Object)
            confirmUrl = OptionalString(self, "confirmUrl");

        string? externalCustomerId = s.TryGetProperty("customer", out JsonElement customer) && customer.ValueKind == JsonValueKind.Object
            ? OptionalString(customer, "externalCustomerId")
            : null;

        return new PokSubscriptionInfo(
            RequiredString(s, "id"),
            OptionalString(s, "planId") ?? string.Empty,
            RequiredString(s, "status"),
            externalCustomerId,
            OptionalDate(s, "currentPeriodStart"),
            OptionalDate(s, "currentPeriodEnd"),
            OptionalDate(s, "nextChargeAt"),
            OptionalDate(s, "trialEndAt"),
            s.TryGetProperty("cyclesCompleted", out JsonElement cc) && cc.TryGetInt32(out int cycles) ? cycles : 0,
            s.TryGetProperty("cancelAtPeriodEnd", out JsonElement cape) && cape.ValueKind == JsonValueKind.True,
            OptionalDate(s, "canceledAt"),
            OptionalDate(s, "endedAt"),
            string.IsNullOrEmpty(confirmUrl) ? null : confirmUrl);
    }

    private static PokDunningPolicy ReadDunningPolicy(JsonElement p)
    {
        List<int> days = [];
        if (p.TryGetProperty("retryIntervalsDays", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            days.AddRange(arr.EnumerateArray().Where(d => d.TryGetInt32(out _)).Select(d => d.GetInt32()));
        return new PokDunningPolicy(
            OptionalString(p, "name") ?? string.Empty,
            days,
            OptionalString(p, "terminalState") ?? string.Empty,
            p.TryGetProperty("isDefault", out JsonElement d2) && d2.ValueKind == JsonValueKind.True);
    }

    private static JsonElement Required(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Object
            ? v
            : throw new ServiceUnavailableException($"POK returned an unexpected response (no {name}).");

    private static string RequiredString(JsonElement e, string name) =>
        OptionalString(e, name) ?? throw new ServiceUnavailableException($"POK returned an unexpected response (no {name}).");

    internal static string? OptionalString(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;

    /// <summary>A number, or a number sent as a string (POK sends amounts as JSON numbers in its docs).</summary>
    internal static decimal? OptionalDecimal(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out JsonElement v))
            return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out decimal number))
            return number;
        return v.ValueKind == JsonValueKind.String
               && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed)
            ? parsed
            : null;
    }

    internal static DateTime? OptionalDate(JsonElement e, string name) =>
        OptionalString(e, name) is { } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime dt)
            ? DateTime.SpecifyKind(dt, DateTimeKind.Utc)
            : null;

    private static string Escape(string segment) => Uri.EscapeDataString(segment);
}
