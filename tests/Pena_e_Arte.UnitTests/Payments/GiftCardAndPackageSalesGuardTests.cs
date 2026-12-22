using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.GiftCards.Commands;
using Pena_e_Arte.Application.Packages.Commands;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Payments;

/// <summary>
/// C-3 (a): gift cards and packages aren't sold online until their payment step exists. Both purchase commands
/// refuse first, so no POK order is opened, no row is saved, and the refusal says nothing about the studio. The
/// path behind the switch stays covered by GiftCardHandlerIntegrationTests and PackageHandlerIntegrationTests.
/// </summary>
public class GiftCardAndPackageSalesGuardTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IPaymentProvider _provider = Substitute.For<IPaymentProvider>();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IReferenceAmountSnapshotter _referenceAmounts = Substitute.For<IReferenceAmountSnapshotter>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GiftCardAndPackageSalesGuardTests()
    {
        // Everything else a purchase needs is in place, as in production: cards on, a connected studio, a package.
        GivenSales(enabled: false);
        _tenant.StudioId.Returns(_studioId);
        _currentUser.Role.Returns("client");
        _currentUser.UserId.Returns(Guid.NewGuid());
        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "Test",
            Slug = "real-studio",
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            IsPublished = true,
            PokMerchantId = "merchant-1",
        });
        _db.SaveChanges();
    }

    [Fact]
    public void EnsureOnSale_SwitchedOff_Refuses()
    {
        ((Action)(() => GiftCardAndPackageSalesGuard.EnsureOnSale(_provider)))
            .Should().Throw<BusinessRuleViolationException>().WithMessage(GiftCardAndPackageSalesGuard.NotOnSaleMessage);
    }

    [Fact]
    public void EnsureOnSale_SwitchedOn_Passes()
    {
        GivenSales(enabled: true);

        ((Action)(() => GiftCardAndPackageSalesGuard.EnsureOnSale(_provider))).Should().NotThrow();
    }

    [Theory]
    [InlineData("real-studio")]
    [InlineData("no-such-studio")]
    public async Task PurchaseGiftCard_SwitchedOff_RefusesTheSameWayWhetherOrNotTheStudioExists(string slug)
    {
        PurchaseGiftCardHandler sut = new(_db, _provider, _referenceAmounts);

        Func<Task> act = () => sut.Handle(
            new PurchaseGiftCardCommand(new PurchaseGiftCardRequest(slug, 50m, "buyer@example.com", null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage(GiftCardAndPackageSalesGuard.NotOnSaleMessage);
        await AssertNothingHappenedAsync();
    }

    [Fact]
    public async Task PurchasePackage_SwitchedOff_RefusesWithoutAHoldOrARow()
    {
        Package package = new() { StudioId = _studioId, Name = "Five sessions", SessionCount = 5, Price = 300m, IsActive = true };
        _db.Packages.Add(package);
        _db.Clients.Add(new Client
        {
            StudioId = _studioId,
            UserId = _currentUser.UserId,
            FirstName = "C",
            LastName = "L",
            Email = "c@example.com",
        });
        await _db.SaveChangesAsync();
        PurchasePackageHandler sut = new(_db, _tenant, _currentUser, _provider, _referenceAmounts);

        Func<Task> act = () => sut.Handle(new PurchasePackageCommand(new PurchasePackageRequest(package.Id)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage(GiftCardAndPackageSalesGuard.NotOnSaleMessage);
        await AssertNothingHappenedAsync();
    }

    private async Task AssertNothingHappenedAsync()
    {
        await _provider.DidNotReceive().CreatePaymentHoldAsync(Arg.Any<PaymentHoldRequest>(), Arg.Any<CancellationToken>());
        _db.GiftCards.Should().BeEmpty();
        _db.PackagePurchases.Should().BeEmpty();
    }

    private void GivenSales(bool enabled) =>
        _provider.Capabilities.Returns(new PaymentProviderCapabilities(
            SupportsAuthCapture: true, SupportsHoldExpiry: true, SupportedCurrencies: ["ALL", "EUR"],
            Environment: "staging", SavedCardsEnabled: true, GiftCardAndPackageSalesEnabled: enabled));
}
