using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class RegisterSoloArtistHandlerTests
{
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly IAuthMailPace _mailPace = Substitute.For<IAuthMailPace>();
    private readonly Guid _userId = Guid.NewGuid();

    public RegisterSoloArtistHandlerTests()
    {
        _appSettings.BaseUrl.Returns(string.Empty);
        _identity.GenerateEmailConfirmationTokenAsync(Arg.Any<Guid>()).Returns("token");
        _db.Plans.Add(new Plan { Id = Guid.NewGuid(), Name = "Free", MaxArtists = 1 });
        _db.SaveChangesAsync().GetAwaiter().GetResult();
    }

    private RegisterSoloArtistHandler CreateSut() => new(
        _db, _identity, _emailRenderer, _notifications, _appSettings, _mailPace,
        NullLogger<RegisterSoloArtistHandler>.Instance);

    private void IdentitySucceeds() =>
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
                 .Returns((true, _userId, Array.Empty<string>()));

    [Fact]
    public async Task Handle_WithTimezone_StoresItOnTheSoloStudio()
    {
        IdentitySucceeds();

        await CreateSut().Handle(
            new RegisterSoloArtistCommand(ValidRequest() with { Timezone = "Europe/Lisbon" }), default);

        _db.Studios.Single().Timezone.Should().Be("Europe/Lisbon");
    }

    [Fact]
    public async Task Handle_WithoutTimezone_KeepsTheDefaultForOldClients()
    {
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        _db.Studios.Single().Timezone.Should().Be("Europe/Tirane");
    }

    [Fact]
    public void Validator_UnknownTimezone_Fails_AndARealOneIsAccepted()
    {
        RegisterSoloArtistValidator validator = new();

        validator.Validate(new RegisterSoloArtistCommand(ValidRequest() with { Timezone = "Mars/Olympus_Mons" }))
            .Errors.Should().Contain(e => e.PropertyName == "Request.Timezone");
        validator.Validate(new RegisterSoloArtistCommand(ValidRequest() with { Timezone = "Europe/Lisbon" }))
            .IsValid.Should().BeTrue();
    }

    private static RegisterSoloArtistRequest ValidRequest() =>
        new("solo@example.com", "Password1!", "Jane", "Doe");

    [Fact]
    public async Task Handle_ValidRequest_CreatesSoloUnpublishedStudioOnFreePlan()
    {
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        studio.IsSolo.Should().BeTrue();
        studio.IsPublished.Should().BeFalse();
        studio.Nipt.Should().BeNull();
        studio.OwnerEmail.Should().Be("solo@example.com");
        studio.IsActive.Should().BeTrue();

        Subscription subscription = _db.Subscriptions.Single();
        subscription.StudioId.Should().Be(studio.Id);
        subscription.Status.Should().Be(SubscriptionStatus.Active);
        subscription.TrialExpiresAt.Should().BeNull();
        subscription.CurrentPeriodEnd.Should().BeCloseTo(DateTime.UtcNow.AddYears(50), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task Handle_ValidRequest_SeedsDefaultWeekdayHours()
    {
        // Without this, a solo studio would have zero StudioHours rows and be permanently
        // unbookable under the ArtistAvailabilityExtensions hard gate — this path creates a
        // Studio too, just like NewStudio's, so needs the same seeding.
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        List<StudioHours> hours = _db.StudioHours.Where(h => h.StudioId == studio.Id).ToList();
        hours.Should().HaveCount(5);
        hours.Should().OnlyContain(h => h.IsOpen);
    }

    [Fact]
    public async Task Handle_ValidRequest_CreatesOwnerRoleIdentityUser()
    {
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        await _identity.Received(1).CreateUserAsync("solo@example.com", "Password1!", "owner", studio.Id, "Jane");
    }

    [Fact]
    public async Task Handle_IdentityFailure_ThrowsBusinessRuleViolationException()
    {
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
                 .Returns((false, Guid.Empty, new[] { "Email already taken." }));

        Func<Task> act = () => CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*Email already taken*");
    }

    [Fact]
    public async Task Handle_IdentityFailure_DoesNotPersistOrphanedStudioOrSubscription()
    {
        // Identity user creation must happen before the Studio/Subscription are saved — otherwise
        // a failure here would leave a Studio+Subscription committed with no owning user.
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
                 .Returns((false, Guid.Empty, new[] { "Email already taken." }));

        Func<Task> act = () => CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        _db.Studios.Should().BeEmpty();
        _db.Subscriptions.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_DuplicateStudioName_SuffixesSlug()
    {
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);
        await CreateSut().Handle(
            new RegisterSoloArtistCommand(new RegisterSoloArtistRequest("solo2@example.com", "Password1!", "Jane", "Doe")),
            default);

        _db.Studios.Select(s => s.Slug).Distinct().Count().Should().Be(2);
    }

    // ── Studio currency (2026-09-27) ─────────────────────────────────────────

    [Fact]
    public async Task Handle_NoCountry_DefaultsToAlbanianLek()
    {
        IdentitySucceeds();

        await CreateSut().Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        Studio studio = _db.Studios.Single();
        studio.CountryCode.Should().Be("AL");
        studio.Currency.Should().Be("ALL");
    }

    [Fact]
    public async Task Handle_PolishCountry_StudioCurrencyFallsBackToAll()
    {
        // Studios may only use ALL or EUR (2026-10-26); Poland's own PLN isn't one of them.
        IdentitySucceeds();
        RegisterSoloArtistRequest req = ValidRequest() with { CountryCode = "PL" };

        await CreateSut().Handle(new RegisterSoloArtistCommand(req), default);

        _db.Studios.Single().Currency.Should().Be("ALL");
    }

    [Fact]
    public async Task Handle_ItalianCountry_StudioCurrencyIsEur()
    {
        IdentitySucceeds();
        RegisterSoloArtistRequest req = ValidRequest() with { CountryCode = "IT" };

        await CreateSut().Handle(new RegisterSoloArtistCommand(req), default);

        _db.Studios.Single().Currency.Should().Be("EUR");
    }

    [Fact]
    public void Validator_CurrencyThatIsNotOffered_Fails()
    {
        RegisterSoloArtistRequest req = ValidRequest() with { CountryCode = "AL", Currency = "USD" };
        new RegisterSoloArtistValidator()
            .ShouldFailOn(new RegisterSoloArtistCommand(req), "Request.Currency");
    }

    [Fact]
    public async Task Handle_ExplicitCurrency_OverridesCountryDefault()
    {
        IdentitySucceeds();
        RegisterSoloArtistRequest req = ValidRequest() with { CountryCode = "AL", Currency = "EUR" };

        await CreateSut().Handle(new RegisterSoloArtistCommand(req), default);

        _db.Studios.Single().Currency.Should().Be("EUR");
    }

    [Fact]
    public async Task Handle_NoFreePlanSeeded_ThrowsInvalidOperationException()
    {
        FakeDbContext dbWithoutPlan = FakeDbContext.Create();
        RegisterSoloArtistHandler sut = new(
            dbWithoutPlan, _identity, _emailRenderer, _notifications, _appSettings, _mailPace,
            NullLogger<RegisterSoloArtistHandler>.Instance);
        IdentitySucceeds();

        Func<Task> act = () => sut.Handle(new RegisterSoloArtistCommand(ValidRequest()), default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
