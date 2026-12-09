using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Services;

/// <summary>
/// S4-auto: <see cref="PokSubscriptionClient.ConfirmWithSavedCardAsync"/> against a fake HTTP handler. Shapes and codes:
/// POK docs, Subscriptions, 25 Nov 2026 ("Start a subscription on a card you already hold"), and the staging run of
/// 8 Dec 2026 (body key <c>cardId</c>; the card id is the source subscription's <c>creditDebitCardId</c>).
/// </summary>
public class PokSubscriptionClientSavedCardTests
{
    private const string MerchantId = "m-1";
    private const string Studio = "0b0f1c1e-5a3f-4a51-9a44-0d6b8f5f7a01";
    private const string CardId = "card-7c1d2e3f-secret-card-id";
    private const string SourcePath = "/merchants/m-1/subscriptions/sub-old";
    private const string ConfirmPath = "/merchants/m-1/subscriptions/sub-new/confirm-with-card";
    private const string Login = """{"data":{"accessToken":"tok-1","expiresAt":"2099-01-01T00:00:00.000Z"}}""";

    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IDatabase _cache = Substitute.For<IDatabase>();
    private readonly ListLogger<PokSubscriptionClient> _logs = new();

    public PokSubscriptionClientSavedCardTests()
    {
        _cache.StringGetAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>()).Returns((RedisValue)RedisValue.Null);
        _cache.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), Arg.Any<When>(), Arg.Any<CommandFlags>())
            .Returns(true);
        _secrets.GetSecretAsync($"platform/pok-merchants/{MerchantId}:keyId", Arg.Any<CancellationToken>()).Returns("kid");
        _secrets.GetSecretAsync($"platform/pok-merchants/{MerchantId}:keySecret", Arg.Any<CancellationToken>()).Returns("ksecret");
    }

    private PokSubscriptionClient Sut(Handler handler)
    {
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_cache);
        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("Pok").Returns(_ => new HttpClient(handler));
        return new PokSubscriptionClient(
            _secrets,
            Options.Create(new PokOptions { BaseUrl = "https://api-staging.pokpay.io" }),
            Options.Create(new PokSubscriptionOptions { ActiveMerchantId = MerchantId }),
            factory, redis, TimeProvider.System, _logs);
    }

    /// <summary>The studio's current subscription as GET returns it: its saved card, the customer (with an email that must
    /// never be logged) and the masked card number (the same).</summary>
    private static string Source(string? cardId = CardId, string externalCustomerId = Studio) =>
        "{\"data\":{\"subscription\":{\"id\":\"sub-old\",\"planId\":\"plan-1\",\"status\":\"active\",\"cyclesCompleted\":2,"
        + "\"creditDebitCardId\":" + (cardId is null ? "null" : "\"" + cardId + "\"") + ","
        + "\"maskedPan\":\"520000******1005\","
        + "\"customer\":{\"email\":\"owner@example.com\",\"externalCustomerId\":\"" + externalCustomerId + "\"}}}}";

    private static string Confirmed(string status = "active", string? chargeStatus = "succeeded") =>
        "{\"statusCode\":200,\"data\":{\"subscription\":{\"id\":\"sub-new\",\"planId\":\"plan-2\",\"status\":\"" + status + "\","
        + "\"currentPeriodStart\":\"2026-12-08T10:00:00.000Z\",\"currentPeriodEnd\":\"2027-01-08T10:00:00.000Z\",\"cyclesCompleted\":1,"
        + "\"creditDebitCardId\":\"" + CardId + "\",\"maskedPan\":\"520000******1005\","
        + "\"customer\":{\"email\":\"owner@example.com\",\"externalCustomerId\":\"" + Studio + "\"}},"
        + "\"charge\":" + (chargeStatus is null ? "null" : "{\"id\":\"ch-9\",\"status\":\"" + chargeStatus + "\",\"amount\":49,\"currencyCode\":\"EUR\"}")
        + ",\"plan\":{\"id\":\"plan-2\"},\"sdkOrder\":{\"id\":\"o-9\"}}}";

    private static Handler Pok(Func<HttpRequestMessage, HttpResponseMessage> confirm, string? source = null) => new(req =>
        req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => Json(Login),
            SourcePath => Json(source ?? Source()),
            ConfirmPath => confirm(req),
            _ => throw new InvalidOperationException(req.RequestUri!.ToString())
        });

    private Task<PokSavedCardResult> Confirm(Handler handler, CancellationToken ct = default) =>
        Sut(handler).ConfirmWithSavedCardAsync(MerchantId, "sub-new", "sub-old", Studio, ct);

    [Fact]
    public async Task The_card_of_the_source_subscription_is_sent_as_cardId_and_an_active_subscription_with_a_succeeded_charge_is_charged()
    {
        Handler handler = Pok(_ => Json(Confirmed()));

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.Charged);
        result.Subscription!.Id.Should().Be("sub-new");
        result.Subscription.Status.Should().Be("active");
        result.Subscription.CurrentPeriodEnd.Should().Be(new DateTime(2027, 1, 8, 10, 0, 0, DateTimeKind.Utc));
        handler.Requests.Single(r => r.Path == SourcePath).Method.Should().Be(HttpMethod.Get);
        Captured confirm = handler.Requests.Single(r => r.Path == ConfirmPath);
        confirm.Method.Should().Be(HttpMethod.Post);
        confirm.Token.Should().Be("tok-1");
        using JsonDocument body = JsonDocument.Parse(confirm.Body);
        body.RootElement.GetProperty("cardId").GetString().Should().Be(CardId);
        // POK refuses any other key (HTTP 400 for "creditDebitCardId", staging 8 Dec 2026).
        body.RootElement.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("cardId");
    }

    [Theory]
    [InlineData("active", "failed")]
    [InlineData("active", null)]
    [InlineData("pending", "succeeded")]
    [InlineData("past_due", "failed")]
    public async Task A_2xx_that_is_not_active_with_a_succeeded_charge_is_unknown_never_charged(string status, string? chargeStatus)
    {
        PokSavedCardResult result = await Confirm(Pok(_ => Json(Confirmed(status, chargeStatus))));

        result.Outcome.Should().Be(PokSavedCardOutcome.Unknown);
        result.Subscription!.Status.Should().Be(status);
    }

    [Theory]
    [InlineData(400, 99553422L, PokSavedCardOutcome.Declined)]        // the bank declined; the subscription stays pending
    [InlineData(406, 99553412L, PokSavedCardOutcome.Declined)]        // never passed 3-D Secure, or expired: needs the customer
    [InlineData(410, 99553410L, PokSavedCardOutcome.Declined)]        // the checkout expired
    [InlineData(400, null, PokSavedCardOutcome.Declined)]             // any other refusal
    [InlineData(404, null, PokSavedCardOutcome.CardUnavailable)]      // "Card not found"
    [InlineData(403, 99553403L, PokSavedCardOutcome.CardUnavailable)] // the card belongs to another merchant
    [InlineData(409, 99553423L, PokSavedCardOutcome.Unknown)]         // another confirmation is running
    [InlineData(410, 99553409L, PokSavedCardOutcome.Unknown)]         // no longer pending: also the answer to a repeat after a success
    public async Task A_refusal_is_classified_from_POKs_codes_and_never_thrown(int http, long? serverCode, PokSavedCardOutcome expected)
    {
        string body = "{\"statusCode\":" + http + (serverCode is null ? "" : ",\"serverStatusCode\":" + serverCode)
            + ",\"message\":\"Refused for owner@example.com\"}";

        PokSavedCardResult result = await Confirm(Pok(_ => Status((HttpStatusCode)http, body)));

        result.Outcome.Should().Be(expected);
        result.HttpStatus.Should().Be(http);
        result.ServerStatusCode.Should().Be(serverCode);
        result.Subscription.Should().BeNull();
    }

    [Fact]
    public async Task A_server_error_on_the_charge_is_unknown_because_the_card_may_have_been_charged()
    {
        PokSavedCardResult result = await Confirm(Pok(_ => Status(HttpStatusCode.BadGateway, "<html>bad gateway</html>")));

        result.Outcome.Should().Be(PokSavedCardOutcome.Unknown);
    }

    [Fact]
    public async Task A_timeout_on_the_charge_is_unknown_and_the_charge_call_is_not_repeated()
    {
        // HttpClient reports its own timeout as a cancellation while the caller's token is not cancelled.
        Handler handler = Pok(_ => throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.Unknown);
        handler.Requests.Count(r => r.Path == ConfirmPath).Should().Be(1, "a charge call is never repeated blindly");
    }

    [Fact]
    public async Task A_network_error_on_the_charge_is_unknown()
    {
        PokSavedCardResult result = await Confirm(Pok(_ => throw new HttpRequestException("connection reset")));

        result.Outcome.Should().Be(PokSavedCardOutcome.Unknown);
    }

    [Fact]
    public async Task The_callers_own_cancellation_is_passed_on()
    {
        using CancellationTokenSource cts = new();
        Handler handler = Pok(_ =>
        {
            cts.Cancel();
            throw new OperationCanceledException(cts.Token);
        });

        Func<Task> act = () => Confirm(handler, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task A_2xx_with_an_unexpected_body_is_unknown()
    {
        PokSavedCardResult result = await Confirm(Pok(_ => Json("""{"statusCode":200,"data":{"ok":true}}""")));

        result.Outcome.Should().Be(PokSavedCardOutcome.Unknown);
        result.Subscription.Should().BeNull();
    }

    [Fact]
    public async Task A_source_subscription_without_a_saved_card_never_reaches_the_charge_call()
    {
        Handler handler = Pok(_ => throw new InvalidOperationException("must not charge"), Source(cardId: null));

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.CardUnavailable);
        handler.Requests.Should().NotContain(r => r.Path == ConfirmPath);
    }

    // POK accepts a saved card for any customer of the merchant (staging, 8 Dec 2026), so the client refuses a source
    // subscription that is not this studio's before POK is asked to charge.
    [Fact]
    public async Task Another_customers_subscription_is_never_a_card_source()
    {
        Handler handler = Pok(_ => throw new InvalidOperationException("must not charge"),
            Source(externalCustomerId: "9d3c2b1a-0000-4000-8000-00000000beef"));

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.CardUnavailable);
        handler.Requests.Should().NotContain(r => r.Path == ConfirmPath);
    }

    [Fact]
    public async Task A_source_subscription_without_a_customer_reference_is_refused()
    {
        const string noCustomer = """{"data":{"subscription":{"id":"sub-old","planId":"plan-1","status":"active","creditDebitCardId":"card-1","customer":{"email":null,"externalCustomerId":null}}}}""";
        Handler handler = Pok(_ => throw new InvalidOperationException("must not charge"), noCustomer);

        (await Confirm(handler)).Outcome.Should().Be(PokSavedCardOutcome.CardUnavailable);
        handler.Requests.Should().NotContain(r => r.Path == ConfirmPath);
    }

    [Theory]
    [InlineData(404)]
    [InlineData(502)]
    public async Task A_source_subscription_that_cannot_be_read_is_no_card_and_nothing_is_charged(int http)
    {
        Handler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => Json(Login),
            SourcePath => Status((HttpStatusCode)http, "{}"),
            _ => throw new InvalidOperationException("must not charge")
        });

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.CardUnavailable);
        handler.Requests.Should().NotContain(r => r.Path == ConfirmPath);
    }

    [Fact]
    public async Task An_expired_token_on_the_charge_is_replaced_once_and_the_card_is_charged_once()
    {
        int confirms = 0;
        Handler handler = Pok(_ => ++confirms == 1 ? Status(HttpStatusCode.Unauthorized, "{}") : Json(Confirmed()));

        PokSavedCardResult result = await Confirm(handler);

        result.Outcome.Should().Be(PokSavedCardOutcome.Charged);
        confirms.Should().Be(2, "a 401 means POK did not process the first request");
    }

    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(502)]
    public async Task No_log_line_carries_the_card_id_an_email_a_card_number_or_a_full_id(int http)
    {
        Handler handler = Pok(_ => http == 200
            ? Json(Confirmed("pending", "failed"))
            : Status((HttpStatusCode)http, """{"statusCode":400,"serverStatusCode":99553422,"message":"Declined for owner@example.com 520000******1005"}"""));

        await Confirm(handler);
        await Confirm(Pok(_ => Json(Confirmed()), Source(externalCustomerId: "someone-else")));

        _logs.Entries.Should().NotBeEmpty();
        foreach (string line in _logs.Entries.Select(e => e.Message))
        {
            line.Should().NotContain(CardId).And.NotContain("example.com").And.NotContain("520000")
                .And.NotContain(Studio).And.NotContain("sub-old").And.NotContain("sub-new").And.NotContain("m-1");
        }
    }

    private static HttpResponseMessage Json(string json) => Status(HttpStatusCode.OK, json);

    private static HttpResponseMessage Status(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record Captured(string Path, HttpMethod Method, string Body, string? Token);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Captured> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Captured(request.RequestUri!.AbsolutePath, request.Method, body, request.Headers.Authorization?.Parameter));
            return respond(request);
        }
    }
}
