using System.Text.Json;
using FluentAssertions;
using FluentValidation.Results;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Billing.PokSubscriptions;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;
using static Pena_e_Arte.UnitTests.Helpers.BillingDetailsTestData;

namespace Pena_e_Arte.UnitTests.Billing.BillingDetails;

/// <summary>
/// RUN17 (D1, D2): the studio's business details for the tax invoice. The rules, the encrypted personal number (never
/// stored, returned, logged or printed in full), and the gate every paid charge passes.
/// </summary>
public class BillingDetailsTests
{
    private static readonly DateTimeOffset Now = new(2031, 3, 5, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IPersonalNumberProtector _protector = Protector();
    private readonly Guid _studioId = Guid.NewGuid();

    public BillingDetailsTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _tenant.IsSet.Returns(true);
    }

    private UpdateMyBillingDetailsHandler UpdateSut(ListLogger<UpdateMyBillingDetailsHandler>? logger = null) =>
        new(_db, _tenant, _protector, new FixedTimeProvider(Now), (Microsoft.Extensions.Logging.ILogger<UpdateMyBillingDetailsHandler>?)logger
            ?? NullLogger<UpdateMyBillingDetailsHandler>.Instance);

    private Task<BillingDetailsResponse> Save(UpdateBillingDetailsRequest request) =>
        UpdateSut().Handle(new UpdateMyBillingDetailsCommand(request), default);

    private StudioBillingDetails Stored() => _db.StudioBillingDetails.AsNoTracking().Single(d => d.StudioId == _studioId);

    // ── the rules ───────────────────────────────────────────────────────────────────────────────────────────

    private static ValidationResult Validate(UpdateBillingDetailsRequest request) =>
        new UpdateMyBillingDetailsValidator().Validate(new UpdateMyBillingDetailsCommand(request));

    [Fact]
    public void A_NIPT_or_a_personal_number_with_a_name_and_an_address_is_valid()
    {
        Validate(NiptRequest()).IsValid.Should().BeTrue();
        Validate(PersonalNumberRequest()).IsValid.Should().BeTrue();
        // Lower case and spaces are normalised, as at registration.
        Validate(NiptRequest() with { Nipt = " x0000 0000t " }).IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("X0000000T")]   // 7 digits
    [InlineData("00000000TT")]  // starts with a digit
    [InlineData("X00000000")]   // no closing letter
    [InlineData("")]
    public void A_NIPT_of_another_shape_is_refused(string nipt) =>
        Validate(NiptRequest() with { Nipt = nipt }).Errors.Should().ContainSingle(e => e.PropertyName.EndsWith("Nipt"));

    [Fact]
    public void A_missing_name_address_city_or_country_is_refused()
    {
        Validate(NiptRequest() with { BillingName = " " }).IsValid.Should().BeFalse();
        Validate(NiptRequest() with { AddressLine = "" }).IsValid.Should().BeFalse();
        Validate(NiptRequest() with { City = "" }).IsValid.Should().BeFalse();
        Validate(NiptRequest() with { CountryCode = "Albania" }).IsValid.Should().BeFalse();
        Validate(NiptRequest() with { IdKind = "Passport" }).IsValid.Should().BeFalse();
    }

    [Fact]
    public void A_personal_number_of_an_unusual_shape_is_accepted_but_symbols_and_implausible_lengths_are_not()
    {
        // §3: the common shape is only a hint on the page; no authoritative rule was found.
        Validate(PersonalNumberRequest("AB12345")).IsValid.Should().BeTrue();
        BillingDetailsRules.HasCommonPersonalNumberShape("AB12345").Should().BeFalse();
        BillingDetailsRules.HasCommonPersonalNumberShape(FakePersonalNumber).Should().BeTrue();

        Validate(PersonalNumberRequest("Z9999-9999Z")).IsValid.Should().BeFalse();
        Validate(PersonalNumberRequest("Z99")).IsValid.Should().BeFalse();
        Validate(PersonalNumberRequest(new string('9', 21))).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Validation_messages_never_repeat_the_value()
    {
        ValidationResult result = Validate(PersonalNumberRequest("Z9999-9999Z") with { BillingName = "" });
        result.Errors.Select(e => e.ErrorMessage).Should().NotContain(m => m.Contains("Z9999"));
    }

    // ── saving: the personal number is encrypted, and only its last three characters come back ─────────────

    [Fact]
    public async Task A_NIPT_is_saved_normalised_with_the_name_and_address()
    {
        BillingDetailsResponse response = await Save(NiptRequest() with { Nipt = "x00000000t", CountryCode = "al" });

        StudioBillingDetails stored = Stored();
        stored.Nipt.Should().Be(FakeNipt);
        stored.CountryCode.Should().Be("AL");
        stored.EncryptedPersonalNumber.Should().BeNull();
        stored.IsComplete.Should().BeTrue();
        stored.UpdatedAt.Should().Be(Now.UtcDateTime);
        response.IdKind.Should().Be("Nipt");
        response.IsComplete.Should().BeTrue();
    }

    [Fact]
    public async Task The_personal_number_column_never_holds_the_plain_value_and_reads_back_with_its_own_protector()
    {
        await Save(PersonalNumberRequest());

        StudioBillingDetails stored = Stored();
        stored.EncryptedPersonalNumber.Should().NotBeNullOrEmpty();
        stored.EncryptedPersonalNumber.Should().NotContain(FakePersonalNumber);
        stored.EncryptedPersonalNumber.Should().NotContain(FakePersonalNumber[1..9]);
        _protector.Unprotect(stored.EncryptedPersonalNumber!).Should().Be(FakePersonalNumber);
        stored.PersonalNumberLast3.Should().Be("99Z");
        stored.Nipt.Should().BeNull();
    }

    [Fact]
    public async Task Another_purpose_cannot_read_the_personal_number()
    {
        EphemeralDataProtectionProvider provider = new();
        IPersonalNumberProtector mine = new Pena_e_Arte.Infrastructure.Services.BillingDetails.PersonalNumberProtector(provider);
        string protectedValue = mine.Protect(FakePersonalNumber);

        Action other = () => provider.CreateProtector("Waitlist.Claim.v1").Unprotect(protectedValue);

        other.Should().Throw<System.Security.Cryptography.CryptographicException>();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task The_owner_gets_the_last_three_characters_only()
    {
        BillingDetailsResponse saved = await Save(PersonalNumberRequest());
        BillingDetailsResponse read = await new GetMyBillingDetailsHandler(_db, _tenant).Handle(new GetMyBillingDetailsQuery(), default);

        foreach (BillingDetailsResponse response in new[] { saved, read })
        {
            response.IdKind.Should().Be("PersonalNumber");
            response.PersonalNumberLast3.Should().Be("99Z");
            JsonSerializer.Serialize(response).Should().NotContain(FakePersonalNumber).And.NotContain(Stored().EncryptedPersonalNumber!);
        }
    }

    [Fact]
    public async Task An_empty_personal_number_keeps_the_stored_one_and_is_refused_when_there_is_none()
    {
        Func<Task> first = () => Save(PersonalNumberRequest(personalNumber: null));
        (await first.Should().ThrowAsync<BusinessRuleViolationException>()).Which.Message.Should().Be("Enter the personal number.");

        await Save(PersonalNumberRequest());
        string before = Stored().EncryptedPersonalNumber!;
        await Save(PersonalNumberRequest(personalNumber: "") with { City = "Vlore" });

        Stored().EncryptedPersonalNumber.Should().Be(before);
        Stored().City.Should().Be("Vlore");
    }

    [Fact]
    public async Task Switching_to_a_NIPT_erases_the_personal_number()
    {
        await Save(PersonalNumberRequest());
        await Save(NiptRequest());

        StudioBillingDetails stored = Stored();
        stored.EncryptedPersonalNumber.Should().BeNull();
        stored.PersonalNumberLast3.Should().BeNull();
        stored.Nipt.Should().Be(FakeNipt);
        _db.StudioBillingDetails.Count().Should().Be(1);
    }

    [Fact]
    public async Task Nothing_sensitive_is_logged_printed_or_audited()
    {
        ListLogger<UpdateMyBillingDetailsHandler> logger = new();
        UpdateMyBillingDetailsCommand command = new(PersonalNumberRequest());

        await UpdateSut(logger).Handle(command, default);
        await UpdateSut(logger).Handle(new UpdateMyBillingDetailsCommand(NiptRequest()), default);

        string everything = string.Join("\n", logger.Entries.Select(e => e.Message))
            + command + command.Request + AuditMetadataBuilder.Build(command);
        logger.Entries.Should().HaveCount(2);
        foreach (string secret in new[] { FakePersonalNumber, FakeNipt, "Test Owner", "Rruga Test", "Durres", "Test Studio" })
            everything.Should().NotContain(secret);
        AuditMetadataBuilder.Build(command).Should().Contain("PersonalNumber");
    }

    [Fact]
    public async Task With_nothing_saved_the_form_starts_from_the_studio_and_a_malformed_studio_NIPT_is_left_out()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Ink Test", Slug = "ink-test", City = "Tirana", CountryCode = "AL", AddressLine1 = "Rruga 3", Nipt = "x00000000t" });
        Guid other = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = other, Name = "Other", Slug = "other", Nipt = "not-a-nipt" });
        await _db.SaveChangesAsync();

        BillingDetailsResponse mine = await new GetMyBillingDetailsHandler(_db, _tenant).Handle(new GetMyBillingDetailsQuery(), default);
        BillingDetailsResponse theirs = await new GetStudioBillingDetailsHandler(_db).Handle(new GetStudioBillingDetailsQuery(other), default);

        mine.IsComplete.Should().BeFalse();
        mine.IdKind.Should().Be("None");
        mine.Prefill.Should().Be(new BillingDetailsPrefill("Ink Test", "Rruga 3", "Tirana", "AL", FakeNipt));
        theirs.Prefill!.Nipt.Should().BeNull();
    }

    // ── the gate: checkout and manual activation (plan change: PokPlanChangeTests) ──────────────────────────

    [Fact]
    public async Task Checkout_without_details_is_refused_before_POK_is_called()
    {
        (Studio studio, _, _, _) = PokCheckoutTestData.Seed(_db, withBillingDetails: false);
        IPokSubscriptionClient pok = Substitute.For<IPokSubscriptionClient>();
        _tenant.StudioId.Returns(studio.Id);
        CreatePokSubscriptionCheckoutHandler sut = new(_db, _tenant, pok, PokTestSettings.Pok(PokCheckoutTestData.Merchant),
            LaunchOfferTestData.Off, new FixedTimeProvider(PokCheckoutTestData.Now), NullLogger<CreatePokSubscriptionCheckoutHandler>.Instance);

        Func<Task> act = () => sut.Handle(new CreatePokSubscriptionCheckoutCommand(
            new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, "Monthly")), default);

        (await act.Should().ThrowAsync<BillingDetailsRequiredException>()).Which.Message.Should().Be(BillingDetailsRequiredException.OwnerMessage);
        pok.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Checkout_passes_with_a_NIPT_or_a_personal_number(bool withNipt)
    {
        (Studio studio, _, _, _) = PokCheckoutTestData.Seed(_db, withBillingDetails: false);
        _tenant.StudioId.Returns(studio.Id);
        await UpdateSut().Handle(new UpdateMyBillingDetailsCommand(withNipt ? NiptRequest() : PersonalNumberRequest()), default);
        IPokSubscriptionClient pok = Substitute.For<IPokSubscriptionClient>();
        pok.CreateSubscriptionAsync(default!, default!, default!, default, default).ReturnsForAnyArgs(
            PokCheckoutTestData.PokSub("poksub-new-0001", "pending", confirmUrl: "https://checkout.example.test/c"));
        CreatePokSubscriptionCheckoutHandler sut = new(_db, _tenant, pok, PokTestSettings.Pok(PokCheckoutTestData.Merchant),
            LaunchOfferTestData.Off, new FixedTimeProvider(PokCheckoutTestData.Now), NullLogger<CreatePokSubscriptionCheckoutHandler>.Instance);

        PokCheckoutResponse result = await sut.Handle(new CreatePokSubscriptionCheckoutCommand(
            new CreatePokCheckoutRequest(PokPlanCatalog.SoloPlanId, "Monthly")), default);

        result.ConfirmUrl.Should().Be("https://checkout.example.test/c");
    }

    private ActivateSubscriptionManuallyHandler ActivateSut() =>
        new(_db, _protector, new FixedTimeProvider(Now), NullLogger<ActivateSubscriptionManuallyHandler>.Instance);

    private async Task<Guid> SeedStudioAndPlan(decimal monthlyPrice)
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Studio", Slug = "studio", OwnerEmail = "owner@test.com" });
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = monthlyPrice });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return plan.Id;
    }

    [Fact]
    public async Task A_paid_manual_activation_without_details_is_refused_and_changes_nothing()
    {
        Guid planId = await SeedStudioAndPlan(49m);

        Func<Task> act = () => ActivateSut().Handle(new ActivateSubscriptionManuallyCommand(_studioId, planId, null, PaymentMethod: "Cash"), default);

        (await act.Should().ThrowAsync<BillingDetailsRequiredException>()).Which.Message.Should().Be(BillingDetailsRequiredException.AdminMessage);
        _db.ChangeTracker.Clear();
        _db.Subscriptions.Should().BeEmpty();
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
        _db.StudioBillingDetails.Should().BeEmpty();
    }

    [Fact]
    public async Task The_admin_enters_the_details_with_the_activation_and_they_are_stored_like_the_owners()
    {
        Guid planId = await SeedStudioAndPlan(49m);

        SubscriptionResponse result = await ActivateSut().Handle(
            new ActivateSubscriptionManuallyCommand(_studioId, planId, "cash", PersonalNumberRequest(), "Cash"), default);

        result.Status.Should().Be("Active");
        StudioBillingDetails stored = Stored();
        stored.IsComplete.Should().BeTrue();
        _protector.Unprotect(stored.EncryptedPersonalNumber!).Should().Be(FakePersonalNumber);
        AuditMetadataBuilder.Build(new ActivateSubscriptionManuallyCommand(_studioId, planId, "cash", PersonalNumberRequest()))
            .Should().Contain("billingDetailsEntered").And.NotContain(FakePersonalNumber).And.NotContain("Test Owner");
    }

    [Fact]
    public async Task A_free_plan_needs_no_details()
    {
        Guid planId = await SeedStudioAndPlan(0m);

        SubscriptionResponse result = await ActivateSut().Handle(new ActivateSubscriptionManuallyCommand(_studioId, planId, null, PaymentMethod: "Cash"), default);

        result.Status.Should().Be("Active");
        _db.StudioBillingDetails.Should().BeEmpty();
    }
}
