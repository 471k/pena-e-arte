using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Application.Payments.Validators;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Payments;

public class DisconnectPokAccountHandlerTests
{
    private static readonly DateTime Now = new(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ISecretsProvider _secrets = Substitute.For<ISecretsProvider>();
    private readonly IPokTokenCache _tokenCache = Substitute.For<IPokTokenCache>();
    private readonly ListLogger<DisconnectPokAccountHandler> _logger = new();
    private readonly Guid _studioId = Guid.NewGuid();
    private string SecretPath => $"studios/{_studioId}/pok";

    private DisconnectPokAccountHandler CreateSut() =>
        new(_db, _secrets, _tokenCache, new FixedTimeProvider(new DateTimeOffset(Now)), _logger);

    private Task Disconnect(int? confirm = null) =>
        CreateSut().Handle(new DisconnectPokAccountCommand(_studioId, confirm), default);

    [Fact]
    public async Task Disconnects_removes_the_reference_and_the_merchant_then_deletes_the_vault_secret()
    {
        await SeedConnectedAsync();

        await Disconnect();

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
        _db.StudioCredentialRefs.Any(c => c.StudioId == _studioId).Should().BeFalse();
        await _secrets.Received(1).DeleteSecretAsync(SecretPath, Arg.Any<CancellationToken>());
        await _tokenCache.Received(1).ForgetAsync(_studioId, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(PaymentStatus.Pending)]
    [InlineData(PaymentStatus.Captured)]
    public async Task A_card_payment_in_progress_refuses_and_changes_nothing(PaymentStatus status)
    {
        await SeedConnectedAsync();
        AddPayment(status, Now.AddHours(-1));
        await _db.SaveChangesAsync();

        Func<Task> act = () => Disconnect();

        (await act.Should().ThrowAsync<PokPaymentsInProgressException>()).Which.Count.Should().Be(1);
        await AssertStillConnectedAsync();
    }

    [Fact]
    public async Task A_card_payment_without_a_pok_order_yet_or_a_cash_one_does_not_block()
    {
        await SeedConnectedAsync();
        AddPayment(PaymentStatus.Pending, Now.AddHours(-1), providerReference: null);
        AddPayment(PaymentStatus.CashPending, Now.AddHours(-1), method: ClientPaymentMethod.Cash, providerReference: null);
        await _db.SaveChangesAsync();

        await Disconnect();

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
    }

    [Fact]
    public async Task A_pending_gift_card_on_a_live_order_refuses_but_an_expired_one_does_not()
    {
        await SeedConnectedAsync();
        _db.GiftCards.Add(GiftCard(Now.AddHours(-2)));
        await _db.SaveChangesAsync();

        Func<Task> act = () => Disconnect();
        await act.Should().ThrowAsync<PokPaymentsInProgressException>();

        // POK's default order lifetime (24 h) has passed: nothing can pay it any more.
        _db.GiftCards.RemoveRange(_db.GiftCards);
        _db.GiftCards.Add(GiftCard(Now.AddMinutes(-CardRefundWindow.OrderLifetimeMinutes - 1)));
        await _db.SaveChangesAsync();

        await Disconnect();
        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
    }

    [Fact]
    public async Task An_unconfirmed_package_purchase_on_a_live_order_refuses()
    {
        await SeedConnectedAsync();
        _db.PackagePurchases.Add(new PackagePurchase
        {
            StudioId = _studioId,
            PackageId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            Amount = 500m,
            Currency = "ALL",
            ProviderReferenceId = "order-1",
            Provider = "pok",
            CreatedAt = Now.AddMinutes(-30),
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => Disconnect();

        (await act.Should().ThrowAsync<PokPaymentsInProgressException>()).Which.Count.Should().Be(1);
        await AssertStillConnectedAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Refundable_card_payments_need_their_number_confirmed(int? confirm)
    {
        await SeedConnectedAsync();
        AddPayment(PaymentStatus.Paid, Now.AddDays(-10), paidAt: Now.AddDays(-10));
        AddPayment(PaymentStatus.Paid, Now.AddDays(-20), paidAt: Now.AddDays(-20));
        AddSavedCard();
        await _db.SaveChangesAsync();

        Func<Task> act = () => Disconnect(confirm);

        PokDisconnectConfirmationRequiredException ex =
            (await act.Should().ThrowAsync<PokDisconnectConfirmationRequiredException>()).Which;
        ex.RefundableCount.Should().Be(2);
        ex.SavedCardCount.Should().Be(1);
        ex.Message.Should().Be("After disconnecting, these 2 card payments can only be refunded from POK Business, not from TattooOS.");
        await AssertStillConnectedAsync();
        _db.SavedPaymentMethods.Single().DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task The_right_refundable_count_disconnects()
    {
        await SeedConnectedAsync();
        AddPayment(PaymentStatus.Paid, Now.AddDays(-10), paidAt: Now.AddDays(-10));
        AddPayment(PaymentStatus.Paid, Now.AddDays(-20), paidAt: Now.AddDays(-20));
        await _db.SaveChangesAsync();

        DisconnectPokAccountCommand command = new(_studioId, 2);
        await CreateSut().Handle(command, default);

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
        command.ShouldAudit.Should().BeTrue();
        command.RefundableCount.Should().Be(2);
    }

    [Fact]
    public async Task Paid_card_payments_past_the_refund_window_need_no_confirmation()
    {
        await SeedConnectedAsync();
        AddPayment(PaymentStatus.Paid, Now.AddDays(-60), paidAt: Now.AddDays(-60));
        AddPayment(PaymentStatus.Refunded, Now.AddDays(-5), paidAt: Now.AddDays(-5));
        await _db.SaveChangesAsync();

        await Disconnect();

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
    }

    [Fact]
    public async Task Saved_client_cards_are_removed_in_the_same_save()
    {
        await SeedConnectedAsync();
        AddSavedCard();
        AddSavedCard();
        _db.SavedPaymentMethods.Add(new SavedPaymentMethod
        {
            StudioId = Guid.NewGuid(), // another studio's card: untouched
            ClientId = Guid.NewGuid(),
            ProviderCardTokenId = "tok-other",
        });
        await _db.SaveChangesAsync();

        DisconnectPokAccountCommand command = new(_studioId, null);
        await CreateSut().Handle(command, default);

        _db.SavedPaymentMethods.Where(s => s.StudioId == _studioId).Should().OnlyContain(s => s.DeletedAt == Now);
        _db.SavedPaymentMethods.Single(s => s.StudioId != _studioId).DeletedAt.Should().BeNull();
        command.SavedCardsRemoved.Should().Be(2);
    }

    [Fact]
    public async Task A_vault_delete_failure_keeps_the_studio_disconnected_and_logs_an_error()
    {
        await SeedConnectedAsync();
        _secrets.DeleteSecretAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new SecretsStoreUnavailableException("vault down", new InvalidOperationException()));

        await Disconnect();

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
        _db.StudioCredentialRefs.Any(c => c.StudioId == _studioId).Should().BeFalse();
        string error = _logger.Messages(LogLevel.Error).Single();
        error.Should().Contain(_studioId.ToString()).And.Contain(SecretPath).And.Contain(nameof(SecretsStoreUnavailableException));
        error.Should().NotContain("merchant-full-id");
    }

    [Fact]
    public async Task An_already_disconnected_studio_is_a_no_op_with_no_audit_entry()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "T", Slug = "t" });
        await _db.SaveChangesAsync();

        DisconnectPokAccountCommand command = new(_studioId, null);
        await CreateSut().Handle(command, default);

        command.ShouldAudit.Should().BeFalse();
        await _secrets.DidNotReceive().DeleteSecretAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_successful_disconnect_is_audited_with_counts_only()
    {
        await SeedConnectedAsync();
        AddSavedCard();
        await _db.SaveChangesAsync();

        DisconnectPokAccountCommand command = new(_studioId, null);
        await CreateSut().Handle(command, default);

        command.ShouldAudit.Should().BeTrue();
        command.AuditAction.Should().Be("Studio.PokAccountDisconnected");
        AuditMetadataBuilder.Build(command).Should().Be("{\"refundableCardPayments\":0,\"savedCardsRemoved\":1}");
    }

    [Fact]
    public async Task A_half_connected_studio_is_cleaned_up()
    {
        // Merchant id without a reference: not "connected", but there is still something to remove.
        _db.Studios.Add(new Studio { Id = _studioId, Name = "T", Slug = "t", PokMerchantId = "merchant-full-id" });
        await _db.SaveChangesAsync();

        await Disconnect();

        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().BeNull();
        await _secrets.Received(1).DeleteSecretAsync(SecretPath, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void The_validator_refuses_a_negative_count()
    {
        DisconnectPokAccountValidator validator = new();
        validator.Validate(new DisconnectPokAccountCommand(_studioId, -1)).IsValid.Should().BeFalse();
        validator.Validate(new DisconnectPokAccountCommand(_studioId, 0)).IsValid.Should().BeTrue();
        validator.Validate(new DisconnectPokAccountCommand(_studioId, null)).IsValid.Should().BeTrue();
        validator.Validate(new DisconnectPokAccountCommand(Guid.Empty, null)).IsValid.Should().BeFalse();
    }

    private async Task SeedConnectedAsync()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "T", Slug = "t", PokMerchantId = "merchant-full-id" });
        _db.StudioCredentialRefs.Add(new StudioCredentialRef
        {
            StudioId = _studioId,
            Provider = CredentialProvider.Pok,
            SecretPath = SecretPath,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task AssertStillConnectedAsync()
    {
        _db.ChangeTracker.Clear();
        _db.Studios.Single(s => s.Id == _studioId).PokMerchantId.Should().Be("merchant-full-id");
        _db.StudioCredentialRefs.Any(c => c.StudioId == _studioId).Should().BeTrue();
        await _secrets.DidNotReceive().DeleteSecretAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private void AddPayment(PaymentStatus status, DateTime createdAt, DateTime? paidAt = null,
        ClientPaymentMethod method = ClientPaymentMethod.Card, string? providerReference = "order-1") =>
        _db.Payments.Add(new Payment
        {
            StudioId = _studioId,
            AppointmentId = Guid.NewGuid(),
            ClientId = Guid.NewGuid(),
            Amount = 50m,
            Currency = "EUR",
            Method = method,
            Status = status,
            Provider = providerReference is null ? string.Empty : "pok",
            ProviderReferenceId = providerReference,
            PaidAt = paidAt,
            CreatedAt = createdAt,
        });

    private GiftCard GiftCard(DateTime createdAt) => new()
    {
        StudioId = _studioId,
        Code = "ABCDEFGHJKMN",
        InitialBalance = 50m,
        RemainingBalance = 50m,
        Currency = "ALL",
        Status = GiftCardStatus.Pending,
        ProviderReferenceId = "order-g",
        CreatedAt = createdAt,
    };

    private void AddSavedCard() => _db.SavedPaymentMethods.Add(new SavedPaymentMethod
    {
        StudioId = _studioId,
        ClientId = Guid.NewGuid(),
        ProviderCardTokenId = $"tok-{Guid.NewGuid():N}",
    });
}
