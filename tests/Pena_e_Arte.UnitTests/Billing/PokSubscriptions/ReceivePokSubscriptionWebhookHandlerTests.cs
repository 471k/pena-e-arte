using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

public class ReceivePokSubscriptionWebhookHandlerTests
{
    private const string PokPlanId = "8b1f0c2e-1111-4a5b-9c8d-000000000001";
    private const string SecretPath = "platform/pok-merchants/m-1/plans/plan-row";
    private const string Secret = "plan-webhook-secret";
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();

    public ReceivePokSubscriptionWebhookHandlerTests()
    {
        _db.PokSubscriptionPlans.Add(new PokSubscriptionPlan
        {
            PlanId = Guid.NewGuid(),
            BillingInterval = BillingInterval.Monthly,
            Currency = "ALL",
            Amount = 2500m,
            PokMerchantId = "m-1",
            PokPlanId = PokPlanId,
            WebhookSecretPath = SecretPath
        });
        _db.SaveChanges();
        _secrets.GetSecretAsync($"{SecretPath}:webhookSecret", Arg.Any<CancellationToken>()).Returns(Secret);
    }

    private ReceivePokSubscriptionWebhookHandler Sut() =>
        new(_db, _secrets, new FixedTimeProvider(Now), _jobs, NullLogger<ReceivePokSubscriptionWebhookHandler>.Instance);

    private static byte[] EventBody(string eventId = "evt-1", string type = "subscription.charged", string planId = PokPlanId) =>
        Encoding.UTF8.GetBytes(
            """{"id":"EVENT_ID","type":"EVENT_TYPE","createdAt":"2026-12-03T09:59:30.000Z","data":{"subscription":{"id":"sub-1","merchantId":"m-1","planId":"PLAN_ID","status":"active","currentPeriodStart":"2026-12-03T09:00:00.000Z","currentPeriodEnd":"2027-01-03T09:00:00.000Z","nextChargeAt":"2027-01-03T09:00:00.000Z","metadata":null},"charge":{"id":"ch-1","status":"succeeded","amount":2500,"currencyCode":"ALL","attemptNumber":1,"failureReason":null}}}"""
                .Replace("EVENT_ID", eventId).Replace("EVENT_TYPE", type).Replace("PLAN_ID", planId));

    private static string Header(byte[] body, string secret = Secret, DateTimeOffset? at = null)
    {
        long t = (at ?? Now).ToUnixTimeSeconds();
        byte[] message = [.. Encoding.ASCII.GetBytes($"{t}."), .. body];
        return $"t={t},v1={Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message))}";
    }

    [Fact]
    public async Task A_verified_event_is_stored_unprocessed_with_its_exact_body()
    {
        byte[] body = EventBody();

        PokWebhookReceipt receipt = await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        receipt.Should().Be(PokWebhookReceipt.Stored);
        PokSubscriptionEvent stored = await _db.PokSubscriptionEvents.SingleAsync();
        stored.EventId.Should().Be("evt-1");
        stored.EventType.Should().Be("subscription.charged");
        stored.PokSubscriptionId.Should().Be("sub-1");
        stored.PokPlanId.Should().Be(PokPlanId);
        stored.SubscriptionStatus.Should().Be("active");
        stored.EventCreatedAt.Should().Be(new DateTime(2026, 12, 3, 9, 59, 30, DateTimeKind.Utc));
        stored.RawBody.Should().Be(Encoding.UTF8.GetString(body));
        stored.ProcessedAt.Should().BeNull();
        // W1 S2: processing is a job, enqueued once the row exists.
        _jobs.Received(1).EnqueuePokSubscriptionEvent(stored.Id);
    }

    [Fact]
    public async Task The_same_event_delivered_again_is_a_duplicate_and_stored_once()
    {
        byte[] body = EventBody();
        await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        PokWebhookReceipt again = await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        again.Should().Be(PokWebhookReceipt.Duplicate);
        (await _db.PokSubscriptionEvents.CountAsync()).Should().Be(1);
        _jobs.Received(1).EnqueuePokSubscriptionEvent(Arg.Any<Guid>()); // the duplicate enqueues nothing
    }

    [Fact]
    public async Task A_bad_signature_is_rejected_and_nothing_is_stored()
    {
        byte[] body = EventBody();

        PokWebhookReceipt receipt = await Sut().Handle(
            new ReceivePokSubscriptionWebhookCommand(body, Header(body, secret: "someone-else")), default);

        receipt.Should().Be(PokWebhookReceipt.Rejected);
        (await _db.PokSubscriptionEvents.AnyAsync()).Should().BeFalse();
        _jobs.DidNotReceiveWithAnyArgs().EnqueuePokSubscriptionEvent(default);
    }

    [Fact]
    public async Task A_replayed_event_older_than_five_minutes_is_rejected()
    {
        byte[] body = EventBody();

        PokWebhookReceipt receipt = await Sut().Handle(
            new ReceivePokSubscriptionWebhookCommand(body, Header(body, at: Now.AddMinutes(-6))), default);

        receipt.Should().Be(PokWebhookReceipt.Rejected);
    }

    [Fact]
    public async Task An_unknown_plan_is_rejected_without_reading_any_secret()
    {
        byte[] body = EventBody(planId: "unknown-plan");

        PokWebhookReceipt receipt = await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        receipt.Should().Be(PokWebhookReceipt.Rejected);
        await _secrets.DidNotReceiveWithAnyArgs().GetSecretAsync(default!, default);
    }

    [Theory]
    [InlineData("""{"id":"evt-1","type":"order.paid","data":{"order":{"id":"o-1"}}}""")]
    [InlineData("""{"type":"subscription.charged","data":{"subscription":{"id":"s","planId":"8b1f0c2e-1111-4a5b-9c8d-000000000001"}}}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public async Task A_body_that_is_not_a_subscription_event_is_rejected(string json)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);

        PokWebhookReceipt receipt = await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        receipt.Should().Be(PokWebhookReceipt.Rejected);
    }

    [Fact]
    public async Task A_plan_whose_secret_is_missing_is_rejected()
    {
        _secrets.GetSecretAsync($"{SecretPath}:webhookSecret", Arg.Any<CancellationToken>())
            .ThrowsAsync(new SecretNotFoundException("missing"));
        byte[] body = EventBody();

        PokWebhookReceipt receipt = await Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        receipt.Should().Be(PokWebhookReceipt.Rejected);
    }

    [Fact]
    public async Task An_unavailable_secrets_store_fails_the_delivery_so_POK_retries()
    {
        _secrets.GetSecretAsync($"{SecretPath}:webhookSecret", Arg.Any<CancellationToken>())
            .ThrowsAsync(new SecretsStoreUnavailableException("sealed", new InvalidOperationException("sealed")));
        byte[] body = EventBody();

        Func<Task> act = () => Sut().Handle(new ReceivePokSubscriptionWebhookCommand(body, Header(body)), default);

        await act.Should().ThrowAsync<SecretsStoreUnavailableException>();
        (await _db.PokSubscriptionEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public void The_validator_refuses_an_oversized_body_and_a_missing_signature()
    {
        ReceivePokSubscriptionWebhookValidator validator = new();

        validator.Validate(new ReceivePokSubscriptionWebhookCommand(
            new byte[ReceivePokSubscriptionWebhookValidator.MaxBodyBytes + 1], "t=1,v1=a")).IsValid.Should().BeFalse();
        validator.Validate(new ReceivePokSubscriptionWebhookCommand([1], "")).IsValid.Should().BeFalse();
        validator.Validate(new ReceivePokSubscriptionWebhookCommand([1], "t=1,v1=a")).IsValid.Should().BeTrue();
    }
}
