using FluentAssertions;
using MediatR;
using NSubstitute;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Validators;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

public class RegisterStudioHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly ISender _sender = Substitute.For<ISender>();

    // The handler reads its clock from TimeProvider, so trial and grace dates are exact here.
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 30, 0, TimeSpan.Zero);

    private RegisterStudioHandler CreateSut() =>
        new(_db, _jobs, _sender, new FixedTimeProvider(Now),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<RegisterStudioHandler>.Instance);

    [Fact]
    public async Task Handle_NewSlug_ReturnsStudioResponse()
    {
        RegisterStudioRequest req = ValidRequest();

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        result.Name.Should().Be(req.Name);
        result.Slug.Should().Be(req.Slug);
        result.City.Should().Be(req.City);
        result.Id.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Handle_NewSlug_PersistsStudioToDb()
    {
        RegisterStudioRequest req = ValidRequest();

        await CreateSut().Handle(new RegisterStudioCommand(req), default);

        _db.Studios.Should().ContainSingle(s => s.Slug == req.Slug);
    }

    [Fact]
    public async Task Handle_NewStudio_DefaultsToPlatformPrimaryTimezone()
    {
        // Confirms the entity's own C# property-initializer default ("Europe/Tirane") survives
        // through the object initializer + EF Core Add()/SaveChangesAsync flow — RegisterStudioCommand
        // never explicitly assigns Timezone, per 2-C's design decision.
        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        result.Timezone.Should().Be("Europe/Tirane");
        _db.Studios.Single().Timezone.Should().Be("Europe/Tirane");
    }

    [Fact]
    public async Task Handle_NewStudio_SeedsDefaultWeekdayHours()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        List<StudioHours> hours = _db.StudioHours.Where(h => h.StudioId == studio.Id).ToList();
        hours.Should().HaveCount(5);
        hours.Should().OnlyContain(h =>
            h.IsOpen && h.StartTime == TimeSpan.FromHours(9) && h.EndTime == TimeSpan.FromHours(18));
        hours.Select(h => h.DayOfWeek).Should().BeEquivalentTo(new[]
        {
            DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
        });
    }

    [Fact]
    public async Task Handle_NewStudio_CreatesTrialingSubscription()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        _db.Subscriptions.Should().ContainSingle(sub =>
            sub.StudioId == studio.Id &&
            sub.Status == SubscriptionStatus.Trialing);
    }

    [Fact]
    public async Task Handle_NewStudio_SetsTrialExpiresAt14DaysFromNow()
    {
        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        DateTime trialEnd = new(2026, 12, 22, 10, 30, 0, DateTimeKind.Utc);
        result.TrialExpiresAt.Should().Be(trialEnd);
        _db.Studios.Single().TrialExpiresAt.Should().Be(trialEnd);
        _db.Subscriptions.Single().TrialExpiresAt.Should().Be(trialEnd);
        _db.Subscriptions.Single().CurrentPeriodEnd.Should().Be(trialEnd);
    }

    [Fact]
    public async Task Handle_NewStudio_SetsGracePeriodEnd21DaysFromNow()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        Domain.Entities.Subscription sub = _db.Subscriptions.Single();
        sub.GracePeriodEnd.Should().Be(new DateTime(2026, 12, 29, 10, 30, 0, DateTimeKind.Utc));
    }

    // -- REF1 (D13): +30 trial days with a valid referral code --

    [Fact]
    public async Task Handle_ValidReferralCode_TrialIs44DaysAndGraceStartsAfterIt()
    {
        ReferralCode code = await SeedReferralCode();

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        // 8 Dec 2026 + 44 days = 21 Jan 2027; the grace period ends 7 days after that.
        DateTime trialEnd = new(2027, 1, 21, 10, 30, 0, DateTimeKind.Utc);
        DateTime graceEnd = new(2027, 1, 28, 10, 30, 0, DateTimeKind.Utc);
        result.TrialExpiresAt.Should().Be(trialEnd);
        Studio studio = _db.Studios.Single(s => s.Id == result.Id);
        studio.TrialExpiresAt.Should().Be(trialEnd);
        studio.PendingReferralCodeId.Should().Be(code.Id);
        Domain.Entities.Subscription sub = _db.Subscriptions.Single();
        sub.Status.Should().Be(SubscriptionStatus.Trialing);
        sub.TrialExpiresAt.Should().Be(trialEnd);
        sub.CurrentPeriodEnd.Should().Be(trialEnd);
        sub.GracePeriodEnd.Should().Be(graceEnd);
    }

    [Fact]
    public async Task Handle_ValidReferralCode_SchedulesTheTrialJobsForTheLongerTrial()
    {
        ReferralCode code = await SeedReferralCode();

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        DateTimeOffset trialEnd = new(2027, 1, 21, 10, 30, 0, TimeSpan.Zero);
        _jobs.Received(1).ScheduleTrialExpiryWarning(result.Id, trialEnd.AddHours(-48));
        _jobs.Received(1).ScheduleTrialExpiry(result.Id, trialEnd);
        _jobs.Received(1).ScheduleGracePeriodEnd(result.Id, trialEnd.AddDays(7));
    }

    [Fact]
    public async Task Handle_NoReferralCode_SchedulesTheTrialJobsForTheStandardTrial()
    {
        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        DateTimeOffset trialEnd = new(2026, 12, 22, 10, 30, 0, TimeSpan.Zero);
        _jobs.Received(1).ScheduleTrialExpiryWarning(result.Id, trialEnd.AddHours(-48));
        _jobs.Received(1).ScheduleTrialExpiry(result.Id, trialEnd);
        _jobs.Received(1).ScheduleGracePeriodEnd(result.Id, trialEnd.AddDays(7));
        _db.Studios.Single().PendingReferralCodeId.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_BlankReferralCode_IsTheStandardTrial(string blank)
    {
        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = blank }), default);

        result.TrialExpiresAt.Should().Be(new DateTime(2026, 12, 22, 10, 30, 0, DateTimeKind.Utc));
        _db.Subscriptions.Single().GracePeriodEnd.Should().Be(new DateTime(2026, 12, 29, 10, 30, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task Handle_UnknownReferralCode_IsRefusedAndNothingIsCreated()
    {
        Func<Task> act = () => CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = "NOSUCHCODE" }), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Referral code is invalid or no longer active.");
        _db.Studios.Should().BeEmpty();
        _db.Subscriptions.Should().BeEmpty();
        _jobs.DidNotReceiveWithAnyArgs().ScheduleTrialExpiry(default, default);
    }

    [Fact]
    public async Task Handle_DeactivatedReferralCode_IsRefusedAndNothingIsCreated()
    {
        ReferralCode code = await SeedReferralCode(isActive: false);

        Func<Task> act = () => CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("Referral code is invalid or no longer active.");
        _db.Studios.Should().ContainSingle("only the referring studio seeded by the test exists");
        _db.Subscriptions.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ExpiredReferralCode_IsRefusedAndNothingIsCreated()
    {
        ReferralCode code = await SeedReferralCode(expiresAt: Now.UtcDateTime.AddSeconds(-1));

        Func<Task> act = () => CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("Referral code has expired.");
        _db.Studios.Should().ContainSingle("only the referring studio seeded by the test exists");
        _db.Subscriptions.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ReferralCodeExpiringThisInstant_IsStillValidAndGetsTheLongerTrial()
    {
        // What makes a code valid is unchanged: it is expired only once its ExpiresAt is before now.
        ReferralCode code = await SeedReferralCode(expiresAt: Now.UtcDateTime);

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        result.TrialExpiresAt.Should().Be(new DateTime(2027, 1, 21, 10, 30, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void TrialPolicy_ReferralBonus_Is30DaysOnTopOfThe14()
    {
        TrialPolicy.Days.Should().Be(14);
        TrialPolicy.ReferralBonusDays.Should().Be(30);
        TrialPolicy.DaysFor(referralCodeApplied: false).Should().Be(14);
        TrialPolicy.DaysFor(referralCodeApplied: true).Should().Be(44);

        DateTime now = new(2026, 12, 8, 10, 30, 0, DateTimeKind.Utc);
        TrialPolicy.StartingAt(now, referralCodeApplied: false)
            .Should().Be(new TrialPeriod(now.AddDays(14), now.AddDays(21)));
        TrialPolicy.StartingAt(now, referralCodeApplied: true)
            .Should().Be(new TrialPeriod(now.AddDays(44), now.AddDays(51)));
    }

    // ── RUN8 REF2: the referrer's card counts the studios that joined with its code ──

    [Fact]
    public async Task Handle_ValidReferralCode_RecordsOneRedemptionForTheNewStudio_WithNoDiscountOrReward()
    {
        ReferralCode code = await SeedReferralCode();

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        ReferralRedemption redemption = _db.ReferralRedemptions.Single();
        redemption.ReferralCodeId.Should().Be(code.Id);
        redemption.NewStudioId.Should().Be(result.Id);
        redemption.RedeemedAt.Should().Be(Now.UtcDateTime);
        redemption.DiscountApplied.Should().BeFalse();
        redemption.ReferrerRewardApplied.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_NoReferralCode_RecordsNoRedemption()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        _db.ReferralRedemptions.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_RefusedReferralCode_RecordsNoRedemption()
    {
        ReferralCode code = await SeedReferralCode(isActive: false);

        Func<Task> act = () => CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { ReferralCode = code.Code }), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        _db.ReferralRedemptions.Should().BeEmpty();
    }

    private async Task<ReferralCode> SeedReferralCode(bool isActive = true, DateTime? expiresAt = null)
    {
        Studio referrer = new()
        {
            Name = "Referring Studio",
            Slug = "referring-studio",
            City = "Tirana",
            OwnerEmail = "referrer@studio.test",
            IsActive = true,
        };
        ReferralCode code = new()
        {
            StudioId = referrer.Id,
            Code = "REF12345",
            IsActive = isActive,
            ExpiresAt = expiresAt,
        };
        _db.Studios.Add(referrer);
        _db.ReferralCodes.Add(code);
        await _db.SaveChangesAsync();
        return code;
    }

    [Fact]
    public async Task Handle_NewStudio_SchedulesAllThreeTrialJobs()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        _jobs.Received(1).ScheduleTrialExpiryWarning(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>());
        _jobs.Received(1).ScheduleTrialExpiry(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>());
        _jobs.Received(1).ScheduleGracePeriodEnd(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>());
    }

    [Fact]
    public async Task Handle_NewStudio_SendsStudioRegisteredNotificationForNewStudio()
    {
        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        await _sender.Received(1).Send(
            Arg.Is<SendStudioRegisteredNotificationCommand>(c => c.StudioId == result.Id),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SlugCollision_AppendsSuffixUntilUnique()
    {
        // Arrange
        _db.Studios.Add(new Studio { Name = "Existing", Slug = "my-studio", City = "Lisbon" });
        _db.Studios.Add(new Studio { Name = "Existing 2", Slug = "my-studio-2", City = "Lisbon" });
        await _db.SaveChangesAsync();

        // Act
        StudioResponse result = await CreateSut()
            .Handle(new RegisterStudioCommand(ValidRequest() with { Slug = "my-studio" }), default);

        // Assert
        result.Slug.Should().Be("my-studio-3");
        _db.Studios.Should().ContainSingle(s => s.Slug == "my-studio-3");
    }

    [Fact]
    public async Task Handle_NewStudio_IsActiveByDefault()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        _db.Studios.Single().IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Handle_ValidNipt_PersistsNiptToStudio()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        _db.Studios.Single().Nipt.Should().Be("L01234567A");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Handle_NoNipt_CreatesTheStudioWithoutOne(string? nipt)
    {
        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { Nipt = nipt }), default);

        _db.Studios.Single().Nipt.Should().BeNull();
        result.Nipt.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Handle_NoNipt_IsNoDuplicateOfAnotherOwnersStudioWithoutOne(string? storedNipt)
    {
        // Every independent artist's studio has none: looking up "no NIPT" would find theirs and refuse this one.
        _db.Studios.Add(new Studio
        {
            Name = "Independent Artist",
            Slug = "independent-artist",
            City = "Lisbon",
            OwnerEmail = "other-owner@example.com",
            Nipt = storedNipt,
            IsActive = true,
        });
        await _db.SaveChangesAsync();

        await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { Slug = "new-studio", Nipt = null }), default);

        _db.Studios.Should().Contain(s => s.Slug == "new-studio" && s.Nipt == null);
    }

    [Fact]
    public async Task Handle_DuplicateNiptDifferentOwner_ThrowsDuplicateNiptException()
    {
        _db.Studios.Add(new Studio
        {
            Name = "Existing",
            Slug = "existing",
            City = "Lisbon",
            OwnerEmail = "other-owner@example.com",
            Nipt = "L01234567A",
            IsActive = true,
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { Slug = "new-studio" }), default);

        await act.Should().ThrowAsync<DuplicateNiptException>();
    }

    [Fact]
    public async Task Handle_DuplicateNiptSameOwnerEmail_Succeeds()
    {
        RegisterStudioRequest firstReq = ValidRequest();
        _db.Studios.Add(new Studio
        {
            Name = "Existing",
            Slug = "existing",
            City = "Lisbon",
            OwnerEmail = firstReq.OwnerEmail,
            Nipt = firstReq.Nipt,
            IsActive = true,
        });
        await _db.SaveChangesAsync();

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(firstReq with { Slug = "second-location" }), default);

        result.Should().NotBeNull();
        _db.Studios.Should().Contain(s => s.Slug == "second-location" && s.Nipt == firstReq.Nipt);
    }

    [Fact]
    public async Task Handle_DuplicateNiptOnInactiveStudio_Succeeds()
    {
        _db.Studios.Add(new Studio
        {
            Name = "Closed Studio",
            Slug = "closed-studio",
            City = "Lisbon",
            OwnerEmail = "other-owner@example.com",
            Nipt = "L01234567A",
            IsActive = false,
        });
        await _db.SaveChangesAsync();

        StudioResponse result = await CreateSut().Handle(
            new RegisterStudioCommand(ValidRequest() with { Slug = "new-studio" }), default);

        result.Should().NotBeNull();
    }

    [Fact]
    public async Task Handle_NewStudio_PersistsTrimmedAddressAndReturnsItInResponse()
    {
        RegisterStudioRequest req = ValidRequest() with { AddressLine1 = "  Rua das Flores 10  " };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        _db.Studios.Single().AddressLine1.Should().Be("Rua das Flores 10");
        result.AddressLine1.Should().Be("Rua das Flores 10");
    }

    [Fact]
    public async Task Handle_NewStudio_BlankAddressLine2AndPostalCode_PersistedAsNull()
    {
        RegisterStudioRequest req = ValidRequest() with { AddressLine2 = "   ", PostalCode = "" };

        await CreateSut().Handle(new RegisterStudioCommand(req), default);

        Studio studio = _db.Studios.Single();
        studio.AddressLine2.Should().BeNull();
        studio.PostalCode.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WithTimezone_StoresItOnTheStudio()
    {
        RegisterStudioRequest req = ValidRequest() with { Timezone = " Europe/Lisbon " };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        _db.Studios.Single().Timezone.Should().Be("Europe/Lisbon");
        result.Timezone.Should().Be("Europe/Lisbon");
    }

    [Fact]
    public async Task Handle_WithoutTimezone_KeepsTheDefaultForOldClients()
    {
        await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        _db.Studios.Single().Timezone.Should().Be("Europe/Tirane");
    }

    private static RegisterStudioRequest ValidRequest() =>
        new("Tinta & Alma", "tinta-alma", "Porto", 41.15, -8.61, "owner@tinta-alma.com", "L01234567A", "Rua Central 5",
            CountryCode: "AL");

    // ── Studio currency (2026-09-27) ─────────────────────────────────────────

    [Fact]
    public async Task Handle_NoCurrency_DefaultsToCountrysCurrency()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "AL", Currency = null };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        result.CountryCode.Should().Be("AL");
        result.Currency.Should().Be("ALL");
        _db.Studios.Single().Currency.Should().Be("ALL");
    }

    [Fact]
    public async Task Handle_KosovoCountry_DefaultsToEur()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "XK", Currency = null };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        result.Currency.Should().Be("EUR");
    }

    [Fact]
    public async Task Handle_CountryWhoseCurrencyIsNotOffered_DefaultsToAll()
    {
        // Studios may only use ALL or EUR (2026-10-26); Japan's own JPY isn't one of them.
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "JP", Currency = null };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        result.Currency.Should().Be("ALL");
    }

    [Fact]
    public async Task Handle_ExplicitCurrency_OverridesCountryDefault()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "AL", Currency = "EUR" };

        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(req), default);

        result.Currency.Should().Be("EUR");
        _db.Studios.Single().Currency.Should().Be("EUR");
    }

    [Fact]
    public async Task Handle_NewStudio_CurrencyIsNeverLocked()
    {
        StudioResponse result = await CreateSut().Handle(new RegisterStudioCommand(ValidRequest()), default);

        result.CurrencyLocked.Should().BeFalse();
    }

    [Fact]
    public void Validator_MissingCountryCode_Fails()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = null };
        new RegisterStudioValidator()
            .ShouldFailOn(new RegisterStudioCommand(req), "Request.CountryCode");
    }

    [Fact]
    public void Validator_UnknownCountryCode_Fails()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "ZZ" };
        new RegisterStudioValidator()
            .ShouldFailOn(new RegisterStudioCommand(req), "Request.CountryCode");
    }

    [Fact]
    public void Validator_UnknownCurrency_Fails()
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "AL", Currency = "EURO" };
        new RegisterStudioValidator()
            .ShouldFailOn(new RegisterStudioCommand(req), "Request.Currency");
    }

    [Theory]
    [InlineData("USD")]
    [InlineData("GBP")]
    [InlineData("JPY")]
    public void Validator_RealCurrencyThatIsNotOffered_Fails(string currency)
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "AL", Currency = currency };
        new RegisterStudioValidator()
            .ShouldFailOn(new RegisterStudioCommand(req), "Request.Currency");
    }

    [Theory]
    [InlineData("ALL")]
    [InlineData("EUR")]
    [InlineData("eur")]
    public void Validator_OfferedCurrency_IsValid(string currency)
    {
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "AL", Currency = currency };
        new RegisterStudioValidator().ShouldBeValid(new RegisterStudioCommand(req));
    }

    [Fact]
    public void Validator_NoCurrencyForCountryWhoseCurrencyIsNotOffered_IsValid()
    {
        // The handler falls back to ALL, so a missing currency is never an error.
        RegisterStudioRequest req = ValidRequest() with { CountryCode = "JP", Currency = null };
        new RegisterStudioValidator().ShouldBeValid(new RegisterStudioCommand(req));
    }

}
