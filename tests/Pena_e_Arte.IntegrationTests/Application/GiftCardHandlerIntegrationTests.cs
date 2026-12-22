using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.GiftCards.Commands;
using Pena_e_Arte.Application.GiftCards.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.ExchangeRates;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

[Collection("Database")]
public class GiftCardHandlerIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task PurchaseGiftCard_ThenReconciliationConfirms_ActivatesCard()
    {
        Guid tenantId = Guid.NewGuid();
        string slug = await SeedPublishedStudio(tenantId);

        IPaymentProvider provider = Substitute.For<IPaymentProvider>();
        provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"],
            GiftCardAndPackageSalesEnabled: true));
        provider.CreatePaymentHoldAsync(Arg.Any<PaymentHoldRequest>(), Arg.Any<CancellationToken>())
            .Returns(("pi_gift_test", "secret_gift_test"));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        PurchaseGiftCardHandler handler = new(db, provider, Substitute.For<IReferenceAmountSnapshotter>());

        PurchaseGiftCardResponse purchaseResult = await handler.Handle(
            new PurchaseGiftCardCommand(new PurchaseGiftCardRequest(slug, 100m, "buyer@example.com", null)), default);

        await using AppDbContext verify1 = fixture.CreateDbContext(tenantId);
        GiftCard card = await verify1.GiftCards.IgnoreQueryFilters().FirstAsync(g => g.Id == purchaseResult.GiftCardId);
        card.Status.Should().Be(GiftCardStatus.Pending);

        provider.GetStatusAsync(Arg.Any<Guid>(), "pi_gift_test", Arg.Any<CancellationToken>())
            .Returns(PaymentProviderStatus.Captured);

        await using AppDbContext reconcileDb = fixture.CreateDbContext(Guid.Empty);
        GiftCardReconciliationJob job = new(reconcileDb, provider, NullLogger<GiftCardReconciliationJob>.Instance);
        await job.RunAsync();

        await using AppDbContext verify2 = fixture.CreateDbContext(tenantId);
        GiftCard confirmed = await verify2.GiftCards.IgnoreQueryFilters().FirstAsync(g => g.Id == purchaseResult.GiftCardId);
        confirmed.Status.Should().Be(GiftCardStatus.Active);
    }

    [Fact]
    public async Task Reconciliation_SkipsAPendingGiftCardOfAStudioThatDisconnectedPok()
    {
        // Disconnect POK refuses while a purchase can still be paid, so only an abandoned order is left; with no keys
        // the job couldn't ask POK about it, so it doesn't try (and logs no error every run).
        Guid tenantId = Guid.NewGuid();
        await SeedPublishedStudio(tenantId, pokConnected: false);
        await using (AppDbContext seed = fixture.CreateDbContext(tenantId))
        {
            seed.GiftCards.Add(new GiftCard
            {
                StudioId = tenantId,
                Code = $"DIS{Guid.NewGuid():N}"[..12].ToUpperInvariant(),
                InitialBalance = 20m,
                RemainingBalance = 20m,
                Currency = "EUR",
                PurchaserEmail = "buyer@example.com",
                Status = GiftCardStatus.Pending,
                ProviderReferenceId = "pi_abandoned_after_disconnect",
            });
            await seed.SaveChangesAsync();
        }

        IPaymentProvider provider = Substitute.For<IPaymentProvider>();
        await using AppDbContext reconcileDb = fixture.CreateDbContext(Guid.Empty);
        await new GiftCardReconciliationJob(reconcileDb, provider, NullLogger<GiftCardReconciliationJob>.Instance).RunAsync();

        await provider.DidNotReceive().GetStatusAsync(tenantId, Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetGiftCardBalance_NeverIncludesPurchaserOrRecipientEmail()
    {
        Guid tenantId = Guid.NewGuid();
        string code = await SeedActiveGiftCard(tenantId, 42m);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GetGiftCardBalanceHandler handler = new(db);

        GiftCardBalanceResponse result = await handler.Handle(new GetGiftCardBalanceQuery(code), default);

        result.RemainingBalance.Should().Be(42m);
        result.Status.Should().Be(GiftCardStatus.Active.ToString());
        // GiftCardBalanceResponse's own shape has no email fields at all — the compiler
        // enforces the "never leaks" guarantee; this assertion documents that intent.
        typeof(GiftCardBalanceResponse).GetProperties()
            .Select(p => p.Name)
            .Should().NotContain(new[] { "PurchaserEmail", "RecipientEmail" });
    }

    [Fact]
    public async Task PurchaseGiftCard_AlbanianEuroStudio_PersistsTheFrozenLekReference()
    {
        Guid tenantId = Guid.NewGuid();
        string slug = await SeedPublishedStudio(tenantId);
        IPaymentProvider provider = Substitute.For<IPaymentProvider>();
        provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"],
            GiftCardAndPackageSalesEnabled: true));
        provider.CreatePaymentHoldAsync(Arg.Any<PaymentHoldRequest>(), Arg.Any<CancellationToken>())
            .Returns(("pi_gift_ref", "secret_gift_ref"));
        IExchangeRateProvider rates = Substitute.For<IExchangeRateProvider>();
        rates.GetLatestAsync("EUR", "ALL", Arg.Any<CancellationToken>())
            .Returns(new ExchangeRateSnapshot(90.74m, new DateOnly(2026, 10, 23), "BoA-Fix", false));

        Guid giftCardId;
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            PurchaseGiftCardHandler handler = new(db, provider,
                new ReferenceAmountSnapshotter(rates, NullLogger<ReferenceAmountSnapshotter>.Instance));
            giftCardId = (await handler.Handle(
                new PurchaseGiftCardCommand(new PurchaseGiftCardRequest(slug, 100m, "buyer@example.com", null)), default)).GiftCardId;
        }

        await using AppDbContext check = fixture.CreateDbContext(tenantId);
        GiftCard stored = await check.GiftCards.SingleAsync(g => g.Id == giftCardId);
        stored.ReferenceAmount.Should().Be(9074m);
        stored.ReferenceRate.Should().Be(90.740000m);
        stored.ReferenceCurrency.Should().Be("ALL");
        stored.ReferenceRateDate.Should().Be(new DateOnly(2026, 10, 23));
        stored.ReferenceRateSource.Should().Be("BoA-Fix");
    }

    private async Task<string> SeedPublishedStudio(Guid tenantId, bool pokConnected = true)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        string slug = $"studio-{Guid.NewGuid():N}";
        ctx.Studios.Add(new Studio
        {
            Id = tenantId,
            Name = "Test Studio",
            Slug = slug,
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            IsPublished = true,
            PokMerchantId = pokConnected ? "merchant-test" : null,
        });
        await ctx.SaveChangesAsync();
        return slug;
    }

    private async Task<string> SeedActiveGiftCard(Guid tenantId, decimal balance)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(tenantId);
        string code = $"BAL{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        ctx.GiftCards.Add(new GiftCard
        {
            StudioId = tenantId,
            Code = code,
            InitialBalance = balance,
            RemainingBalance = balance,
            PurchaserEmail = "buyer@example.com",
            Status = GiftCardStatus.Active,
            Provider = "pok",
        });
        await ctx.SaveChangesAsync();
        return code;
    }
}
