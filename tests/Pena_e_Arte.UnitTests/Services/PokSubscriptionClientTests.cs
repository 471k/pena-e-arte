using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Services;

/// <summary>PokSubscriptionClient against a fake HTTP handler and a fake Redis (shapes: POK docs, Subscriptions, 25 Nov 2026).</summary>
public class PokSubscriptionClientTests
{
    private const string MerchantId = "m-1";
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IDatabase _cache = Substitute.For<IDatabase>();

    public PokSubscriptionClientTests()
    {
        _cache.StringGetAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>()).Returns((RedisValue)RedisValue.Null);
        _cache.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<When>(), Arg.Any<CommandFlags>())
            .Returns(true);
        _secrets.GetSecretAsync($"platform/pok-merchants/{MerchantId}:keyId", Arg.Any<CancellationToken>()).Returns("kid");
        _secrets.GetSecretAsync($"platform/pok-merchants/{MerchantId}:keySecret", Arg.Any<CancellationToken>()).Returns("ksecret");
    }

    private PokSubscriptionClient Sut(Handler handler, string? activeMerchant = MerchantId)
    {
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_cache);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("Pok").Returns(_ => new HttpClient(handler));
        return new PokSubscriptionClient(
            _secrets,
            Options.Create(new PokOptions { BaseUrl = "https://api-staging.pokpay.io" }),
            Options.Create(new PokSubscriptionOptions { ActiveMerchantId = activeMerchant }),
            factory, redis, TimeProvider.System, NullLogger<PokSubscriptionClient>.Instance);
    }

    private const string Login = """{"data":{"accessToken":"tok-1","tokenType":"bearer","expiresIn":"28800000","expiresAt":"2099-01-01T00:00:00.000Z"}}""";

    private const string PendingSubscription = """
        {"statusCode":200,"data":{"subscription":{"id":"sub-1","merchantId":"m-1","planId":"plan-1","planName":null,
        "amount":2500,"currencyCode":"ALL","customer":{"email":null,"externalCustomerId":"studio-7"},"status":"pending",
        "currentPeriodStart":null,"currentPeriodEnd":null,"nextChargeAt":null,"trialEndAt":null,"cyclesCompleted":0,
        "cancelAtPeriodEnd":false,"canceledAt":null,"endedAt":null,"metadata":null,
        "_self":{"confirmUrl":"https://pay-staging.pokpay.io/subscriptions/sub-1","confirmDeeplink":""}},
        "plan":{"id":"plan-1"},"charge":{"id":"ch-1"},"sdkOrder":{"id":"o-1"}}}
        """;

    [Fact]
    public async Task CreateSubscription_logs_in_sends_plan_and_customer_and_returns_the_checkout_page()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => Json(Login),
            "/merchants/m-1/subscriptions" => Json(PendingSubscription),
            _ => throw new InvalidOperationException(req.RequestUri!.ToString())
        });

        PokSubscriptionInfo sub = await Sut(handler).CreateSubscriptionAsync(MerchantId, "plan-1", "studio-7", 30, default);

        sub.Id.Should().Be("sub-1");
        sub.Status.Should().Be("pending");
        sub.ExternalCustomerId.Should().Be("studio-7");
        sub.ConfirmUrl.Should().Be("https://pay-staging.pokpay.io/subscriptions/sub-1");
        Captured create = handler.Requests.Single(r => r.Path == "/merchants/m-1/subscriptions");
        create.Token.Should().Be("tok-1");
        using JsonDocument body = JsonDocument.Parse(create.Body);
        body.RootElement.GetProperty("planId").GetString().Should().Be("plan-1");
        body.RootElement.GetProperty("externalCustomerId").GetString().Should().Be("studio-7");
        body.RootElement.GetProperty("expiresAfterMinutes").GetInt32().Should().Be(30);
        // Only the three fields POK accepts on create.
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("planId", "externalCustomerId", "expiresAfterMinutes");
    }

    [Fact]
    public async Task CreatePlan_returns_the_plan_id_and_the_one_time_webhook_secret_and_never_sets_a_POK_trial()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Json("""{"data":{"subscriptionPlan":{"id":"plan-9","webhookSecret":"abc123","isActive":true}}}"""));

        PokCreatedPlan plan = await Sut(handler).CreatePlanAsync(MerchantId,
            new PokPlanSpec("Studio monthly", null, 3500m, "ALL", "monthly", null, "https://api.example/hook", null, null), default);

        plan.Should().Be(new PokCreatedPlan("plan-9", "abc123"));
        using JsonDocument body = JsonDocument.Parse(handler.Requests.Last().Body);
        body.RootElement.GetProperty("trialDays").ValueKind.Should().Be(JsonValueKind.Null);
        body.RootElement.GetProperty("currencyCode").GetString().Should().Be("ALL");
        body.RootElement.GetProperty("frequency").GetString().Should().Be("monthly");
    }

    [Fact]
    public async Task GetSubscription_returns_null_when_POK_does_not_know_it()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Status(HttpStatusCode.NotFound, """{"statusCode":404,"serverStatusCode":99553404,"message":"x"}"""));

        (await Sut(handler).GetSubscriptionAsync(MerchantId, "nope", default)).Should().BeNull();
    }

    [Fact]
    public async Task An_expired_token_is_replaced_once_and_the_request_repeated()
    {
        int calls = 0;
        Handler handler = new(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/sdk/login")
                return Json(Login);
            return ++calls == 1 ? Status(HttpStatusCode.Unauthorized, "{}") : Json(PendingSubscription);
        });

        PokSubscriptionInfo? sub = await Sut(handler).GetSubscriptionAsync(MerchantId, "sub-1", default);

        sub!.Id.Should().Be("sub-1");
        handler.Requests.Count(r => r.Path == "/auth/sdk/login").Should().Be(2);
    }

    [Fact]
    public async Task A_refusal_carries_POKs_status_code_but_never_its_message()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Status(HttpStatusCode.Forbidden,
                """{"statusCode":403,"serverStatusCode":12008409,"message":"Recurring subscriptions are not enabled for customer@example.com"}"""));

        Func<Task> act = () => Sut(handler).CreateSubscriptionAsync(MerchantId, "plan-1", "studio-7", 30, default);

        PokSubscriptionRequestRejectedException ex = (await act.Should().ThrowAsync<PokSubscriptionRequestRejectedException>()).Which;
        ex.HttpStatus.Should().Be(403);
        ex.ServerStatusCode.Should().Be(PokSubscriptionRequestRejectedException.SubscriptionsNotEnabled);
        ex.Message.Should().NotContain("example.com");
    }

    [Fact]
    public async Task A_server_error_is_an_outage()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Status(HttpStatusCode.BadGateway, "<html>bad gateway</html>"));

        Func<Task> act = () => Sut(handler).CancelSubscriptionAsync(MerchantId, "sub-1", atPeriodEnd: true, default);

        (await act.Should().ThrowAsync<ServiceUnavailableException>()).Which
            .Should().NotBeOfType<PokSubscriptionRequestRejectedException>();
    }

    [Fact]
    public async Task Missing_platform_credentials_fail_closed_without_calling_POK()
    {
        _secrets.GetSecretAsync($"platform/pok-merchants/{MerchantId}:keyId", Arg.Any<CancellationToken>())
            .ThrowsAsync(new SecretNotFoundException("missing"));
        Handler handler = new(_ => throw new InvalidOperationException("must not call POK"));

        Func<Task> act = () => Sut(handler).GetDunningPolicyAsync(MerchantId, default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void No_active_merchant_configured_reads_as_not_set_up()
    {
        Sut(new Handler(_ => Json("{}")), activeMerchant: "  ").ActiveMerchantId.Should().BeNull();
        Sut(new Handler(_ => Json("{}"))).Environment.Should().Be("staging");
    }

    [Fact]
    public async Task UpdateCard_reads_the_top_level_confirm_url()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Json("""{"data":{"confirmUrl":"https://pay-staging.pokpay.io/subscriptions/sub-1/update","subscription":{"id":"sub-1","planId":"plan-1","status":"active"},"plan":null,"charge":null,"sdkOrder":{"id":"o-2","amount":100}}}"""));

        PokSubscriptionInfo sub = await Sut(handler).StartCardUpdateAsync(MerchantId, "sub-1", 60, default);

        sub.ConfirmUrl.Should().Be("https://pay-staging.pokpay.io/subscriptions/sub-1/update");
    }

    [Fact]
    public async Task RetryCharge_reports_a_decline_as_not_charged()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Json("""{"data":{"subscription":{"id":"sub-1","planId":"plan-1","status":"past_due","nextChargeAt":null},"charged":false,"failureReason":"INSUFFICIENT_FUND","csResponseCode":"51"}}"""));

        PokRetryChargeResult result = await Sut(handler).RetryChargeAsync(MerchantId, "sub-1", default);

        result.Charged.Should().BeFalse();
        result.FailureReason.Should().Be("INSUFFICIENT_FUND");
        result.Subscription.Status.Should().Be("past_due");
        result.Subscription.NextChargeAt.Should().BeNull();
    }

    [Fact]
    public async Task ListEvents_reads_payload_events_and_the_page_count()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Json("""{"data":{"subscriptionEvents":[{"id":"evt-1","type":"subscription.past_due","createdAt":"2026-12-02T08:00:00.000Z","payload":{"subscription":{"id":"sub-1","planId":"plan-1","status":"past_due"}}}],"countData":{"recordCount":31,"pageCount":3}}}"""));

        PokSubscriptionEventPage page = await Sut(handler).ListEventsAsync(
            MerchantId, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 1, 15, default);

        page.PageCount.Should().Be(3);
        PokSubscriptionEventRecord e = page.Events.Single();
        e.EventId.Should().Be("evt-1");
        e.PokSubscriptionId.Should().Be("sub-1");
        e.SubscriptionStatus.Should().Be("past_due");
        handler.Requests.Last().Query.Should().Contain("dateFrom=2026-12-01T00%3A00%3A00.0000000Z");
    }

    // DUP1: provisioning lists the merchant's active plans before it creates one.
    [Fact]
    public async Task ListActivePlans_reads_every_page_of_active_plans_with_their_frozen_terms()
    {
        Handler handler = new(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/auth/sdk/login")
                return Json(Login);
            return req.RequestUri.Query.Contains("page=1&")
                ? Json("""{"data":{"subscriptionPlans":[{"id":"plan-1","name":"TattooOS Solo (monthly)","amount":2000,"currencyCode":"ALL","frequency":"monthly","totalCycles":null,"isActive":true,"hasSubscriptions":false,"webhookUrl":"https://api.example/hook","createdAt":"2026-12-08T10:00:00.000Z"}],"countData":{"recordCount":2,"pageCount":2}}}""")
                : Json("""{"data":{"subscriptionPlans":[{"id":"plan-2","name":"TattooOS Solo (yearly)","amount":"220.50","currencyCode":"EUR","frequency":"annually","totalCycles":12,"isActive":true,"hasSubscriptions":true,"webhookUrl":null,"createdAt":"2026-12-08T11:00:00.000Z"}],"countData":{"recordCount":2,"pageCount":2}}}""");
        });

        IReadOnlyList<PokPlanInfo> plans = await Sut(handler).ListActivePlansAsync(MerchantId, default);

        plans.Should().Equal(
            new PokPlanInfo("plan-1", "TattooOS Solo (monthly)", 2000m, "ALL", "monthly", null, true, false,
                "https://api.example/hook", new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc)),
            new PokPlanInfo("plan-2", "TattooOS Solo (yearly)", 220.50m, "EUR", "annually", 12, true, true,
                null, new DateTime(2026, 12, 8, 11, 0, 0, DateTimeKind.Utc)));
        List<Captured> lists = handler.Requests.Where(r => r.Path == "/merchants/m-1/subscription-plans").ToList();
        lists.Should().HaveCount(2);
        lists.Should().OnlyContain(r => r.Method == HttpMethod.Get && r.Query.Contains("isActive=true") && r.Query.Contains("pageSize=100"));
        lists[1].Query.Should().Contain("page=2&");
    }

    [Fact]
    public async Task ListActivePlans_with_no_plans_is_one_request_and_an_empty_list()
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath == "/auth/sdk/login"
            ? Json(Login)
            : Json("""{"data":{"subscriptionPlans":[],"countData":{"recordCount":0,"pageCount":0}}}"""));

        IReadOnlyList<PokPlanInfo> plans = await Sut(handler).ListActivePlansAsync(MerchantId, default);

        plans.Should().BeEmpty();
        handler.Requests.Count(r => r.Path == "/merchants/m-1/subscription-plans").Should().Be(1);
    }

    private static HttpResponseMessage Json(string json) => Status(HttpStatusCode.OK, json);

    private static HttpResponseMessage Status(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Captured(string Path, string Query, HttpMethod Method, string Body, string? Token);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(request.RequestUri!.AbsolutePath, request.RequestUri.Query, request.Method, body,
                request.Headers.Authorization?.Parameter));
            return respond(request);
        }
    }
}
