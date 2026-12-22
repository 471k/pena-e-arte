using System.Net;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Services;

/// <summary>
/// Covers PokPaymentProvider's own logic (credential resolution, token caching, request shaping,
/// status mapping) against a fake HTTP handler and a fake Redis — never a real POK sandbox call
/// (no staging credentials existed when this was written). See the provider's own doc comment for
/// what still needs verifying against a real staging transaction before production use.
/// </summary>
public class PokPaymentProviderTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IDatabase _cache = Substitute.For<IDatabase>();
    private readonly Guid _studioId = Guid.NewGuid();
    private const string MerchantId = "merchant-abc";
    private const string SecretPath = "studios/test/pok";

    public PokPaymentProviderTests()
    {
        // No token cached and no other request holds the refresh lock, by default.
        _cache.StringGetAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>()).Returns((RedisValue)RedisValue.Null);
        _cache.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), When.NotExists, Arg.Any<CommandFlags>())
            .Returns(true);
        _cache.StringSetAsync(Arg.Any<RedisKey>(), Arg.Any<RedisValue>(), Arg.Any<TimeSpan?>(), When.Always, Arg.Any<CommandFlags>())
            .Returns(true);
        _cache.KeyDeleteAsync(Arg.Any<RedisKey>(), Arg.Any<CommandFlags>()).Returns(true);

        _secrets.GetSecretAsync($"{SecretPath}:keyId", Arg.Any<CancellationToken>()).Returns("key-id-value");
        _secrets.GetSecretAsync($"{SecretPath}:keySecret", Arg.Any<CancellationToken>()).Returns("key-secret-value");
    }

    private PokPaymentProvider CreateSut(FakeHttpMessageHandler handler, PokOptions? options = null, bool cardDepositsEnabled = true,
        string appBaseUrl = "https://app.example.test", bool savedCardsEnabled = false, ILogger<PokPaymentProvider>? logger = null,
        ILogger<PokAuthClient>? authLogger = null, bool giftCardAndPackageSalesEnabled = false)
    {
        IAppSettings appSettings = Substitute.For<IAppSettings>();
        appSettings.BaseUrl.Returns(appBaseUrl);
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(_cache);

        IHttpClientFactory factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient("Pok").Returns(_ => new HttpClient(handler));

        PokAuthClient authClient = new(
            _db, _secrets,
            Options.Create(options ?? new PokOptions { BaseUrl = "https://api-staging.pokpay.io" }),
            factory, redis, authLogger ?? NullLogger<PokAuthClient>.Instance);

        return new PokPaymentProvider(
            authClient,
            Options.Create(new CardDepositOptions
            {
                CardDepositsEnabled = cardDepositsEnabled,
                SavedCardsEnabled = savedCardsEnabled,
                GiftCardAndPackageSalesEnabled = giftCardAndPackageSalesEnabled,
            }),
            appSettings,
            logger ?? NullLogger<PokPaymentProvider>.Instance);
    }

    private async Task SeedConnectedStudioAsync()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "T", Slug = "t", PokMerchantId = MerchantId });
        _db.StudioCredentialRefs.Add(new StudioCredentialRef
        {
            StudioId = _studioId,
            Provider = CredentialProvider.Pok,
            SecretPath = SecretPath,
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_StudioNotConnected_ThrowsWithoutAnyHttpCall()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "T", Slug = "t", PokMerchantId = null });
        await _db.SaveChangesAsync();

        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));
        PokPaymentProvider sut = CreateSut(handler);

        Func<Task> act = () => sut.CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 100m, "ALL"), default);

        await act.Should().ThrowAsync<PaymentProviderNotConnectedException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_HappyPath_LogsInAndCreatesOrderWithWholeUnitAmount()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => JsonResponse(
                """{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        (string providerReferenceId, string clientToken) = await sut.CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 150m, "ALL", HoldDurationMinutes: 1440), default);

        providerReferenceId.Should().Be("order-abc");
        clientToken.Should().Be("order-abc");
        handler.Requests.Should().Contain(r => r.Path == "/auth/sdk/login");
        CapturedRequest createReq = handler.Requests.Single(r => r.Path.EndsWith("/sdk-orders"));
        createReq.Path.Should().Be($"/merchants/{MerchantId}/sdk-orders");
        // Whole-unit decimal in, whole-unit decimal out — ToPokAmount's documented
        // (unverified-against-a-real-sandbox) assumption. No more x100/÷100 anywhere.
        createReq.Body.Should().Contain("\"amount\":150");
        createReq.Body.Should().Contain("\"autoCapture\":false");
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_CaptureImmediately_CreatesAnAutoCaptureOrder()
    {
        // C-4 (2026-10-22): card deposits are charged when the client pays.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        await sut.CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 150m, "ALL", HoldDurationMinutes: 1440, CaptureImmediately: true),
            default);

        handler.Requests.Single(r => r.Path.EndsWith("/sdk-orders")).Body.Should().Contain("\"autoCapture\":true");
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_SendsOurPaymentResultPagesAsRedirectUrls()
    {
        // G-12: without these POK sends a hosted-page payer to its own dead default URL.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler, appBaseUrl: "https://app.example.test/");
        Guid paymentId = Guid.NewGuid();

        await sut.CreatePaymentHoldAsync(new PaymentHoldRequest(_studioId, paymentId, 150m, "ALL"), default);

        using JsonDocument body = JsonDocument.Parse(handler.Requests.Single(r => r.Path.EndsWith("/sdk-orders")).Body);
        body.RootElement.GetProperty("redirectUrl").GetString()
            .Should().Be($"https://app.example.test/payment-result?status=paid&payment={paymentId:D}");
        body.RootElement.GetProperty("failRedirectUrl").GetString()
            .Should().Be($"https://app.example.test/payment-result?status=failed&payment={paymentId:D}");
    }

    [Theory]
    [InlineData("http://localhost:8081")]
    [InlineData("")]
    public async Task CreatePaymentHoldAsync_NonHttpsBaseUrl_OmitsRedirectUrls(string appBaseUrl)
    {
        // A local http stack must never risk POK refusing the order; the fields are left out entirely.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler, appBaseUrl: appBaseUrl);

        await sut.CreatePaymentHoldAsync(new PaymentHoldRequest(_studioId, Guid.NewGuid(), 150m, "ALL"), default);

        using JsonDocument body = JsonDocument.Parse(handler.Requests.Single(r => r.Path.EndsWith("/sdk-orders")).Body);
        body.RootElement.TryGetProperty("redirectUrl", out _).Should().BeFalse();
        body.RootElement.TryGetProperty("failRedirectUrl", out _).Should().BeFalse();
    }

    [Theory]
    [InlineData("ALL", 300000, "*about 226,000 ALL (2,500 EUR)*")]
    [InlineData("EUR", 3000, "*2,500 EUR per payment*")]
    public async Task CreatePaymentHoldAsync_AmountAbovePokLimit_TellsTheClientTheCardLimit(
        string currency, int amount, string expectedMessage)
    {
        // 1 Nov 2026: POK production refuses any order above 2,500 EUR with this exact 400 (its text says 1000 EUR).
        // Before, the client saw "POK request failed (400).".
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => StatusResponse(HttpStatusCode.BadRequest,
                """{"statusCode":400,"message":"The maximum amount of 1000 EUR per transaction was exceeded","errors":[]}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });

        Func<Task> act = () => CreateSut(handler).CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), amount, currency), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage(expectedMessage))
            .Which.Message.Should().Contain("pay in cash").And.NotContain("POK");
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_OtherBadRequest_StaysAGenericProviderFailure()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/sdk-orders") => StatusResponse(HttpStatusCode.BadRequest,
                """{"statusCode":400,"message":"\"currencyCode\" must be one of [EUR, ALL]","errors":[]}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });

        Func<Task> act = () => CreateSut(handler).CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 150m, "ALL"), default);

        (await act.Should().ThrowAsync<ServiceUnavailableException>().WithMessage("POK request failed (400)."))
            .Which.Should().NotBeOfType<PokAmountLimitExceededException>();
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_UnsupportedCurrency_ThrowsWithoutAnyHttpCall()
    {
        // Defence in depth behind CardCurrencyGuard (which every caller already runs) — this
        // provider must never accept a currency it can't actually charge in.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));
        PokPaymentProvider sut = CreateSut(handler);

        Func<Task> act = () => sut.CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 3000m, "JPY"), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*JPY*");
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_SecretMissingInVault_AsksTheOwnerToReconnect()
    {
        await SeedConnectedStudioAsync();
        _secrets.GetSecretAsync($"{SecretPath}:keyId", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new SecretNotFoundException("no secret")));
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));

        Func<Task> act = () => CreateSut(handler).CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 1234m, "ALL"), default);

        await act.Should().ThrowAsync<PaymentProviderNotConnectedException>().WithMessage("*Reconnect POK*");
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_VaultSealed_IsATemporaryOutageNotReconnect()
    {
        // C-8: before, a sealed Vault told every owner to reconnect POK. Now it's a 503.
        await SeedConnectedStudioAsync();
        _secrets.GetSecretAsync($"{SecretPath}:keyId", Arg.Any<CancellationToken>())
            .Returns(Task.FromException<string>(new SecretsStoreUnavailableException(
                "sealed", new VaultSharp.Core.VaultApiException(HttpStatusCode.ServiceUnavailable, "Vault is sealed"))));
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));

        Func<Task> act = () => CreateSut(handler).CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 1234m, "ALL"), default);

        await act.Should().ThrowAsync<ServiceUnavailableException>()
            .WithMessage(PokAuthClient.CardPaymentsTemporarilyUnavailableMessage);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public void Capabilities_ReportTheCardDepositsSwitch()
    {
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));

        CreateSut(handler, cardDepositsEnabled: true).Capabilities.CardPaymentsEnabled.Should().BeTrue();
        CreateSut(handler, cardDepositsEnabled: false).Capabilities.CardPaymentsEnabled.Should().BeFalse();
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Capabilities_SavedCardsOnlyWhenBothSwitchesAreOn(bool cardDeposits, bool savedCards, bool expected)
    {
        // C-9: saved cards need their own switch AND card deposits; never one without the other.
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));

        CreateSut(handler, cardDepositsEnabled: cardDeposits, savedCardsEnabled: savedCards)
            .Capabilities.SavedCardsEnabled.Should().Be(expected);
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, false)]
    public void Capabilities_GiftCardAndPackageSalesOnlyWhenBothSwitchesAreOn(bool cardDeposits, bool sales, bool expected)
    {
        // C-3: selling gift cards and packages needs its own switch AND card deposits; never one without the other.
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));

        CreateSut(handler, cardDepositsEnabled: cardDeposits, giftCardAndPackageSalesEnabled: sales)
            .Capabilities.GiftCardAndPackageSalesEnabled.Should().Be(expected);
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_CardPaymentsSwitchedOff_ThrowsWithoutAnyHttpCall()
    {
        // Defence in depth behind CardCurrencyGuard for the C-13 kill switch.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(_ => throw new InvalidOperationException("Should not call POK."));
        PokPaymentProvider sut = CreateSut(handler, cardDepositsEnabled: false);

        Func<Task> act = () => sut.CreatePaymentHoldAsync(
            new PaymentHoldRequest(_studioId, Guid.NewGuid(), 1234m, "ALL"), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage(CardCurrencyGuard.CardPaymentsSwitchedOffMessage);
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CaptureAsync_StillWorksWithCardPaymentsSwitchedOff()
    {
        // Switching card payments off must never strand a deposit already on hold.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok-123","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/capture") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler, cardDepositsEnabled: false);

        Func<Task> act = () => sut.CaptureAsync(_studioId, "order-abc", 617m, "ALL", default);

        await act.Should().NotThrowAsync();
        handler.Requests.Should().Contain(r => r.Path.EndsWith("/capture"));
    }

    [Fact]
    public async Task RefundAsync_PokRefusesForItsAgeLimit_ThrowsTheRefundWindowException_WithoutTheOrderId()
    {
        // 2 Dec 2026: POK staging answered this exact 400 to a refund of an order older than 55 days. Before, it was the
        // generic "POK request failed (400)." and the staff member had no idea what to do.
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/refund") => StatusResponse(HttpStatusCode.BadRequest,
                """{"statusCode":400,"message":"SDKORDER NOT ELIGIBLE FOR REFUND AFTER 55 DAYS","errors":[]}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        ListLogger<PokAuthClient> authLogger = new();

        Func<Task> act = () => CreateSut(handler, authLogger: authLogger).RefundAsync(_studioId, "order-old-123", 50m, "EUR", default);

        (await act.Should().ThrowAsync<CardRefundWindowClosedException>())
            .Which.Message.Should().Be(CardRefundWindowClosedException.StaffMessage).And.NotContain("order-old-123");
        authLogger.Messages(LogLevel.Warning).Should().ContainSingle(m => m.Contains("refund window") && m.Contains(_studioId.ToString()));
        authLogger.Entries.Should().NotContain(e => e.Message.Contains("order-old-123"));
    }

    [Fact]
    public async Task RefundAsync_SendsWholeUnitDecimalAmount()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/refund") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        await sut.RefundAsync(_studioId, "order-abc", 22.78m, "EUR", default);

        CapturedRequest refundReq = handler.Requests.Single(r => r.Path.EndsWith("/refund"));
        refundReq.Body.Should().Contain("\"refundAmount\":22.78");
    }

    // POK production answered 400 to "refundAmount": null (client cancellation, 28 Oct 2026), so a
    // full refund must name the amount too.
    [Fact]
    public async Task RefundAsync_FullRefund_SendsTheAmountNeverNull()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/refund") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        await sut.RefundAsync(_studioId, "order-abc", 100m, "ALL", default);

        CapturedRequest refundReq = handler.Requests.Single(r => r.Path.EndsWith("/refund"));
        refundReq.Body.Should().Contain("\"refundAmount\":100");
        refundReq.Body.Should().NotContain("null");
    }

    [Fact]
    public async Task RefundAsync_ZeroAmount_ThrowsWithoutCallingPok()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req =>
            throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"));
        PokPaymentProvider sut = CreateSut(handler);

        Func<Task> act = () => sut.RefundAsync(_studioId, "order-abc", 0m, "ALL", default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        handler.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task CaptureAsync_PartialAmount_SendsWholeUnitAmount()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/capture") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-abc"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        await sut.CaptureAsync(_studioId, "order-abc", 617m, "ALL", default);

        CapturedRequest captureReq = handler.Requests.Single(r => r.Path.EndsWith("/capture"));
        captureReq.Path.Should().Be($"/merchants/{MerchantId}/sdk-orders/order-abc/capture");
        captureReq.Body.Should().Contain("\"amount\":617");
        // A partial capture never needs to read the order first.
        handler.Requests.Should().NotContain(r => r.Method == HttpMethod.Get);
    }

    [Fact]
    public async Task CaptureAsync_Partial409WithSameCapturedAmount_Succeeds()
    {
        PokPaymentProvider sut = await CreatePartialCapture409SutAsync("""{"data":{"sdkOrder":{"id":"order-abc","capturedAmount":617}}}""");

        Func<Task> act = () => sut.CaptureAsync(_studioId, "order-abc", 617m, "ALL", default);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CaptureAsync_Partial409WithDifferentCapturedAmount_Throws()
    {
        // POK already captured the order IN FULL: accepting the 409 would record a released
        // remainder that was in fact charged.
        PokPaymentProvider sut = await CreatePartialCapture409SutAsync("""{"data":{"sdkOrder":{"id":"order-abc","capturedAmount":1234}}}""");

        Func<Task> act = () => sut.CaptureAsync(_studioId, "order-abc", 617m, "ALL", default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
    }

    [Fact]
    public async Task CaptureAsync_Partial409WithoutCapturedAmount_Throws()
    {
        PokPaymentProvider sut = await CreatePartialCapture409SutAsync("""{"data":{"sdkOrder":{"id":"order-abc"}}}""");

        Func<Task> act = () => sut.CaptureAsync(_studioId, "order-abc", 617m, "ALL", default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
    }

    private async Task<PokPaymentProvider> CreatePartialCapture409SutAsync(string orderJson)
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/capture") => new HttpResponseMessage(HttpStatusCode.Conflict),
            _ => JsonResponse(orderJson),
        });
        return CreateSut(handler);
    }

    [Fact]
    public async Task CreatePaymentHoldAsync_TokenAlreadyCached_SkipsLogin()
    {
        await SeedConnectedStudioAsync();
        _cache.StringGetAsync($"pok:token:{_studioId}", Arg.Any<CommandFlags>())
            .Returns((RedisValue)"cached-token");

        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => throw new InvalidOperationException("Should not re-login with a cached token."),
            var p when p.EndsWith("/sdk-orders") => JsonResponse("""{"data":{"sdkOrder":{"id":"order-xyz"}}}"""),
            _ => throw new InvalidOperationException($"Unexpected call to {req.RequestUri}"),
        });
        PokPaymentProvider sut = CreateSut(handler);

        await sut.CreatePaymentHoldAsync(new PaymentHoldRequest(_studioId, Guid.NewGuid(), 10m, "ALL"), default);

        handler.Requests.Should().ContainSingle().Which.BearerToken.Should().Be("cached-token");
    }

    // The first five rows are real POK staging shapes, sanitised to flags only: created, expired
    // and the two paid shapes were read from the merchant-scoped GET on 2026-10-07; the held shape
    // was observed on staging 2026-10-14 (release gate T1/T9: an autoCapture:false order after
    // 3-D Secure, before capture). The last five rows are synthetic edge cases (runbook §3.1).
    [Theory]
    [InlineData("""{"data":{"sdkOrder":{"autoCapture":false,"isConfirmed":false,"canBeCaptured":false,"isCaptured":false,"isCompleted":false,"isCanceled":false,"isRefunded":false,"capturedAmount":0,"status":"created"}}}""", PaymentProviderStatus.Pending)]
    [InlineData("""{"data":{"sdkOrder":{"autoCapture":true,"isConfirmed":false,"canBeCaptured":false,"isCaptured":false,"isCompleted":false,"isCanceled":false,"isRefunded":false,"capturedAmount":0,"status":"expired"}}}""", PaymentProviderStatus.Pending)]
    [InlineData("""{"data":{"sdkOrder":{"autoCapture":true,"isConfirmed":true,"canBeCaptured":false,"isCaptured":true,"isCompleted":true,"isCanceled":false,"isRefunded":false,"capturedAmount":100,"status":"paid"}}}""", PaymentProviderStatus.Captured)]
    [InlineData("""{"data":{"sdkOrder":{"autoCapture":false,"isConfirmed":true,"canBeCaptured":false,"isCaptured":true,"isCompleted":true,"isCanceled":false,"isRefunded":false,"capturedAmount":60,"status":"paid"}}}""", PaymentProviderStatus.Captured)]
    [InlineData("""{"data":{"sdkOrder":{"autoCapture":false,"isConfirmed":true,"canBeCaptured":true,"isCaptured":false,"isCompleted":false,"isCanceled":false,"isRefunded":false,"capturedAmount":0,"status":"awaiting_capture"}}}""", PaymentProviderStatus.Authorized)]
    [InlineData("""{"data":{"sdkOrder":{"isRefunded":true}}}""", PaymentProviderStatus.Refunded)]
    [InlineData("""{"data":{"sdkOrder":{"isCanceled":true}}}""", PaymentProviderStatus.Canceled)]
    [InlineData("""{"data":{"sdkOrder":{"canBeCaptured":true}}}""", PaymentProviderStatus.Authorized)]
    [InlineData("""{"data":{"sdkOrder":{"isCompleted":true}}}""", PaymentProviderStatus.Failed)]
    [InlineData("""{"data":{"sdkOrder":{}}}""", PaymentProviderStatus.Pending)]
    public async Task GetStatusAsync_MapsRealPokFlagShapesToNormalizedStatus(string orderJson, PaymentProviderStatus expected)
    {
        PaymentProviderStatus? result = await GetStatusForOrderJsonAsync(orderJson);

        result.Should().Be(expected);
    }

    [Fact]
    public async Task GetStatusAsync_HeldOrderWithIsCompleted_IsNotReportedAsCaptured()
    {
        // Regression for the pre-gate MapStatus, which checked isCompleted before canBeCaptured:
        // a held order with isCompleted:true would have mapped to Captured and been marked Paid
        // without ever being captured, so the hold lapsed and the studio was never paid. Staging
        // kept isCompleted false while held (2026-10-14); this synthetic shape stays as a guard.
        PaymentProviderStatus? result = await GetStatusForOrderJsonAsync(
            """{"data":{"sdkOrder":{"autoCapture":false,"isConfirmed":true,"canBeCaptured":true,"isCaptured":false,"isCompleted":true,"capturedAmount":0}}}""");

        result.Should().NotBe(PaymentProviderStatus.Captured);
        result.Should().Be(PaymentProviderStatus.Authorized);
    }

    [Fact]
    public async Task GetStatusAsync_NullUndocumentedFields_DoNotThrow()
    {
        PaymentProviderStatus? result = await GetStatusForOrderJsonAsync(
            """{"data":{"sdkOrder":{"isConfirmed":null,"isCaptured":null,"capturedAmount":null,"status":null}}}""");

        result.Should().Be(PaymentProviderStatus.Pending);
    }

    private async Task<PaymentProviderStatus?> GetStatusForOrderJsonAsync(string orderJson)
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            _ => JsonResponse(orderJson),
        });
        PokPaymentProvider sut = CreateSut(handler);

        return await sut.GetStatusAsync(_studioId, "order-1", default);
    }

    [Fact]
    public async Task GetStatusAsync_OrderNotFound_ReturnsNull()
    {
        await SeedConnectedStudioAsync();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse(
                """{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        PokPaymentProvider sut = CreateSut(handler);

        PaymentProviderStatus? result = await sut.GetStatusAsync(_studioId, "order-missing", default);

        result.Should().BeNull();
    }

    // --- Provider-action logging (2026-11-04) ----------------------------------------------
    // A successful capture, refund or release writes one Information line, so "did we call POK for
    // this payment" is answerable from our own logs. The full POK order id must never reach it.

    private const string FullOrderId = "9dcc1d8d-4e5f-4a6b-8c7d-0123456789ab";
    private const string OrderRef8 = "9dcc1d8d";
    private static readonly Guid OurPaymentId = Guid.Parse("652d0d5c-1111-2222-3333-444455556666");

    private static string OrderJson(string fields) => "{\"data\":{\"sdkOrder\":{" + fields + "}}}";

    private static string EchoedOrderJson(string reference = "652d0d5c-1111-2222-3333-444455556666") => OrderJson(
        $"\"id\":\"{FullOrderId}\",\"amount\":1234,\"finalAmount\":1234,\"currencyCode\":\"ALL\",\"capturedAmount\":1234,\"merchantCustomReference\":\"{reference}\"");

    private async Task<(PokPaymentProvider Sut, CapturingLogger Logs)> CreateLoggingSutAsync(
        Func<string, HttpResponseMessage>? onAction = null, string? orderJson = null)
    {
        await SeedConnectedStudioAsync();
        string json = orderJson ?? EchoedOrderJson();
        FakeHttpMessageHandler handler = new(req => req.RequestUri!.AbsolutePath switch
        {
            "/auth/sdk/login" => JsonResponse("""{"data":{"accessToken":"tok","expiresAt":"2099-01-01T00:00:00Z"}}"""),
            var p when p.EndsWith("/capture") || p.EndsWith("/refund") || p.EndsWith("/cancel") =>
                onAction?.Invoke(p) ?? JsonResponse(json),
            _ => JsonResponse(json),
        });
        CapturingLogger logs = new();
        return (CreateSut(handler, logger: logs), logs);
    }

    private static Task RunActionAsync(PokPaymentProvider sut, string action, Guid studioId) => action switch
    {
        "capture" => sut.CaptureAsync(studioId, FullOrderId, default),
        "partial-capture" => sut.CaptureAsync(studioId, FullOrderId, 617m, "ALL", default),
        "refund" => sut.RefundAsync(studioId, FullOrderId, 234m, "ALL", default),
        "cancel" => sut.CancelAsync(studioId, FullOrderId, default),
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    [Theory]
    [InlineData("capture", 1234, "captured")]
    [InlineData("partial-capture", 617, "captured")]
    [InlineData("refund", 234, "refunded")]
    [InlineData("cancel", 1234, "canceled")]
    public async Task MutatingAction_Succeeds_LogsOneInformationLineWithStructuredProperties(
        string action, int expectedAmount, string expectedOutcome)
    {
        (PokPaymentProvider sut, CapturingLogger logs) = await CreateLoggingSutAsync();

        await RunActionAsync(sut, action, _studioId);

        LogEntry line = logs.Entries.Should().ContainSingle(e => e.Properties.ContainsKey("Action")).Subject;
        line.Level.Should().Be(LogLevel.Information);
        line.Properties["Action"].Should().Be(action);
        line.Properties["PaymentId"].Should().Be(OurPaymentId);
        line.Properties["StudioId"].Should().Be(_studioId);
        line.Properties["OrderRef"].Should().Be(OrderRef8);
        line.Properties["Amount"].Should().Be((decimal)expectedAmount);
        line.Properties["Currency"].Should().Be("ALL");
        line.Properties["Outcome"].Should().Be(expectedOutcome);
        // Structured, not interpolated: the template keeps its placeholders.
        line.Template.Should().Contain("{OrderRef}").And.Contain("{PaymentId}");
    }

    // The test worth having: fails if a full POK order id ever reaches the log, in the rendered
    // message or in any structured property, on any mutating path.
    [Theory]
    [InlineData("capture")]
    [InlineData("partial-capture")]
    [InlineData("refund")]
    [InlineData("cancel")]
    public async Task MutatingAction_NeverLogsTheFullOrderIdOrTheMerchantId(string action)
    {
        (PokPaymentProvider sut, CapturingLogger logs) = await CreateLoggingSutAsync();

        await RunActionAsync(sut, action, _studioId);

        logs.Entries.Should().NotBeEmpty();
        foreach (LogEntry entry in logs.Entries)
        {
            entry.Message.Should().NotContain(FullOrderId).And.NotContain(MerchantId);
            entry.Properties.Values.Select(v => v?.ToString() ?? "")
                .Should().NotContain(v => v.Contains(FullOrderId) || v.Contains(MerchantId));
        }
        logs.Entries.Should().Contain(e => e.Message.Contains(OrderRef8));
    }

    [Fact]
    public async Task MutatingAction_ReferenceThatIsNotAGuid_IsNeverLogged()
    {
        // An order created outside the app (POK dashboard, a probe) can carry free text.
        (PokPaymentProvider sut, CapturingLogger logs) =
            await CreateLoggingSutAsync(orderJson: EchoedOrderJson(reference: "Jane Doe deposit"));

        await sut.RefundAsync(_studioId, FullOrderId, 234m, "ALL", default);

        LogEntry line = logs.Entries.Should().ContainSingle(e => e.Properties.ContainsKey("Action")).Subject;
        line.Properties["PaymentId"].Should().BeNull();
        logs.Entries.Should().NotContain(e => e.Message.Contains("Jane Doe"));
    }

    [Fact]
    public async Task Cancel_OrderAlreadyGone_LogsNotFoundOutcome()
    {
        (PokPaymentProvider sut, CapturingLogger logs) =
            await CreateLoggingSutAsync(onAction: _ => new HttpResponseMessage(HttpStatusCode.NotFound));

        await sut.CancelAsync(_studioId, FullOrderId, default);

        LogEntry line = logs.Entries.Should().ContainSingle(e => e.Properties.ContainsKey("Action")).Subject;
        line.Properties["Outcome"].Should().Be("not-found");
        line.Properties["OrderRef"].Should().Be(OrderRef8);
    }

    [Fact]
    public async Task PartialCapture_IdempotentRetry409_LogsAlreadyCaptured()
    {
        (PokPaymentProvider sut, CapturingLogger logs) = await CreateLoggingSutAsync(
            onAction: _ => new HttpResponseMessage(HttpStatusCode.Conflict),
            orderJson: OrderJson($"\"id\":\"{FullOrderId}\",\"capturedAmount\":617,\"merchantCustomReference\":\"{OurPaymentId}\""));

        await sut.CaptureAsync(_studioId, FullOrderId, 617m, "ALL", default);

        LogEntry line = logs.Entries.Should().ContainSingle(e => e.Properties.ContainsKey("Action")).Subject;
        line.Properties["Outcome"].Should().Be("already-captured");
        line.Properties["PaymentId"].Should().Be(OurPaymentId);
    }

    [Fact]
    public async Task PartialCapture_Refused409_LogsNoSuccessLine()
    {
        // Already captured IN FULL: the call throws, so it must not also claim success.
        (PokPaymentProvider sut, CapturingLogger logs) = await CreateLoggingSutAsync(
            onAction: _ => new HttpResponseMessage(HttpStatusCode.Conflict),
            orderJson: OrderJson($"\"id\":\"{FullOrderId}\",\"capturedAmount\":1234"));

        Func<Task> act = () => sut.CaptureAsync(_studioId, FullOrderId, 617m, "ALL", default);

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        logs.Entries.Should().NotContain(e => e.Properties.ContainsKey("Action"));
        logs.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task GetStatusAsync_WritesNoProviderActionLine()
    {
        // Polled by the reconciliation jobs: not a mutating action. (Its own pre-existing
        // order-flags diagnostic line, added at the release gate, is unchanged and not asserted here.)
        (PokPaymentProvider sut, CapturingLogger logs) = await CreateLoggingSutAsync();

        await sut.GetStatusAsync(_studioId, FullOrderId, default);

        logs.Entries.Should().NotContain(e => e.Properties.ContainsKey("Action"));
        logs.Entries.Should().NotContain(e => e.Message.Contains(FullOrderId));
    }

    private sealed record LogEntry(LogLevel Level, string Message, string Template, IReadOnlyDictionary<string, object?> Properties);

    /// <summary>Records level, rendered message and the structured properties Serilog would receive.</summary>
    private sealed class CapturingLogger : ILogger<PokPaymentProvider>
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Dictionary<string, object?> properties = [];
            string template = "";
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
            {
                foreach (KeyValuePair<string, object?> pair in pairs)
                {
                    if (pair.Key == "{OriginalFormat}")
                        template = pair.Value?.ToString() ?? "";
                    else
                        properties[pair.Key] = pair.Value;
                }
            }
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), template, properties));
        }
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private static HttpResponseMessage StatusResponse(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    /// <summary>Path, method, and body captured eagerly — the SUT disposes its own
    /// HttpRequestMessage right after sending, so recording the live object (and its content)
    /// would read as disposed by the time an assertion inspects it.</summary>
    private sealed record CapturedRequest(string Path, HttpMethod Method, string Body, string? BearerToken);

    private sealed class FakeHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new CapturedRequest(
                request.RequestUri!.AbsolutePath, request.Method, body, request.Headers.Authorization?.Parameter));
            return respond(request);
        }
    }
}
