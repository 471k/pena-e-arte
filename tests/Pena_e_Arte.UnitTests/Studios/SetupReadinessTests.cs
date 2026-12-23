using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

/// <summary>
/// E05a (O02): setup readiness measures whether the owner has reviewed each area, not whether a row
/// exists. Registration seeds opening hours, so "hours rows exist" is true for every new studio and
/// proves nothing. The point of this suite is that a studio with only seeded rows is never "set up".
/// </summary>
public class SetupReadinessTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public SetupReadinessTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Ink", Slug = _studioId.ToString("N")[..8], OwnerEmail = "o@ink.test" });
        _db.SaveChanges();
    }

    // ── the pure derivation ─────────────────────────────────────────────────

    [Fact]
    public void Hours_NoRows_IsNotConfigured_EvenIfOnceConfirmed() =>
        SetupReadiness.Hours(false, Now.UtcDateTime).Should().Be(SetupAreaState.NotConfigured);

    [Fact]
    public void Hours_SeededRowsNobodyConfirmed_AreDefaultUnreviewed() =>
        SetupReadiness.Hours(true, null).Should().Be(SetupAreaState.DefaultUnreviewed);

    [Fact]
    public void Hours_Confirmed_AreReviewed() =>
        SetupReadiness.Hours(true, Now.UtcDateTime).Should().Be(SetupAreaState.Reviewed);

    [Fact]
    public void BookingPage_NotShared_IsNotConfigured_Shared_IsReviewed()
    {
        SetupReadiness.BookingPage(null).Should().Be(SetupAreaState.NotConfigured);
        SetupReadiness.BookingPage(Now.UtcDateTime).Should().Be(SetupAreaState.Reviewed);
    }

    [Theory]
    [InlineData(false, SetupAreaState.NotConfigured)]
    [InlineData(true, SetupAreaState.Reviewed)]
    public void OwnerCreatedAreas_HaveNoDefaultState(bool anyExist, SetupAreaState expected) =>
        SetupReadiness.OwnerCreated(anyExist).Should().Be(expected);

    // STUDIO-ARTIST-BOOK (23 Dec 2026): an artist nobody can book is as good as none, and the detail says which it is.
    [Theory]
    [InlineData(false, false, SetupAreaState.NotConfigured, null)]
    [InlineData(true, false, SetupAreaState.NotConfigured, SetupReadiness.NoWorkingHours)]
    [InlineData(true, true, SetupAreaState.Reviewed, null)]
    public void Artists_AreDoneOnceSomeoneCanBeBooked(bool anyArtist, bool anyWorkingDay, SetupAreaState state, string? detail) =>
        SetupReadiness.Artists(anyArtist, anyWorkingDay).Should().Be((state, detail));

    // ── the handler ─────────────────────────────────────────────────────────

    [Fact]
    public async Task ANewStudio_WithOnlyRegistrationsHours_IsNotSetUp()
    {
        SeedRegistrationHours();

        Dictionary<string, string> states = await States();

        states.Should().Equal(new Dictionary<string, string>
        {
            ["Artists"] = "NotConfigured",
            ["Services"] = "NotConfigured",
            ["PortfolioPhotos"] = "NotConfigured",
            ["CoverPhoto"] = "NotConfigured",
            ["Description"] = "NotConfigured",
            ["Logo"] = "NotConfigured",
            ["BookingPage"] = "NotConfigured",
            ["DepositRules"] = "NotConfigured",
            ["Hours"] = "DefaultUnreviewed",
            ["PayModel"] = "DefaultUnreviewed",
            ["Contact"] = "NotConfigured",
        });
        states.Values.Should().NotContain("Reviewed", "nothing here was done by the owner");
    }

    [Fact]
    public async Task AStudioWithNoHoursAtAll_IsNotConfigured()
    {
        (await States())["Hours"].Should().Be("NotConfigured");
    }

    [Fact]
    public async Task DepositRules_AreReviewedOnceTheOwnerCreatesOne()
    {
        _db.DepositRules.Add(new DepositRule { StudioId = _studioId, Name = "Standard", AmountFixed = 50m, IsActive = true });
        await _db.SaveChangesAsync();

        (await States())["DepositRules"].Should().Be("Reviewed");
    }

    [Fact]
    public async Task Artists_StayOpenUntilOneHasAWorkingDay()
    {
        async Task<(string State, string? Detail)> Artists()
        {
            SetupAreaResponse area = (await Read()).Areas.Single(a => a.Area == "Artists");
            return (area.State, area.Detail);
        }
        (await Artists()).Should().Be(("NotConfigured", null));

        // Someone who left, with a schedule still there: neither an artist nor a working day.
        Artist left = new() { StudioId = _studioId, FirstName = "C", LastName = "D", Email = "c@d.test", IsActive = false };
        _db.Artists.Add(left);
        AddDay(left, isAvailable: true);
        (await Artists()).Should().Be(("NotConfigured", null));

        Artist artist = new() { StudioId = _studioId, FirstName = "A", LastName = "B", Email = "a@b.test" };
        _db.Artists.Add(artist);
        AddDay(artist, isAvailable: false);
        (await Artists()).Should().Be(("NotConfigured", "NoWorkingHours"));

        _db.ArtistSchedules.Single(s => s.ArtistId == artist.Id).IsAvailable = true;
        _db.SaveChanges();
        (await Artists()).Should().Be(("Reviewed", null));

        void AddDay(Artist who, bool isAvailable)
        {
            _db.ArtistSchedules.Add(new ArtistSchedule
            {
                StudioId = _studioId,
                ArtistId = who.Id,
                DayOfWeek = DayOfWeek.Monday,
                IsAvailable = isAvailable,
                StartTime = new TimeSpan(9, 0, 0),
                EndTime = new TimeSpan(18, 0, 0),
            });
            _db.SaveChanges();
        }
    }

    [Fact]
    public async Task Contact_IsDoneWithAPhoneNumber()
    {
        Studio studio = _db.Studios.Single(s => s.Id == _studioId);
        studio.PhoneNumber = "";
        _db.SaveChanges();
        (await States())["Contact"].Should().Be("NotConfigured", "an empty number is no number");

        studio.PhoneNumber = "+355 69 000 0000";
        _db.SaveChanges();
        (await States())["Contact"].Should().Be("Reviewed");
    }

    [Fact]
    public async Task Contact_IsDoneWithAStudiosOwnSocialAccount_NotAnArtists()
    {
        _db.SocialAccountLinks.Add(new SocialAccountLink
        {
            StudioId = _studioId,
            SubjectType = SocialLinkSubjectType.Artist,
            SubjectId = Guid.NewGuid(),
            Platform = SocialPlatform.Instagram,
            Handle = "someone",
        });
        _db.SaveChanges();
        (await States())["Contact"].Should().Be("NotConfigured", "that one belongs to an artist");

        _db.SocialAccountLinks.Add(new SocialAccountLink
        {
            StudioId = _studioId,
            SubjectType = SocialLinkSubjectType.Studio,
            SubjectId = _studioId,
            Platform = SocialPlatform.Instagram,
            Handle = "ink",
        });
        _db.SaveChanges();
        (await States())["Contact"].Should().Be("Reviewed");
    }

    [Fact]
    public async Task SavingTheHoursForm_MarksThemReviewed_EvenUnchanged()
    {
        SeedRegistrationHours();

        await new UpsertStudioHoursHandler(_db, _tenant).Handle(
            new UpsertStudioHoursCommand([new StudioHoursEntryDto(DayOfWeek.Monday, new TimeSpan(9, 0, 0), new TimeSpan(18, 0, 0), true)]),
            default);

        SetupReadinessResponse response = await Read();
        SetupAreaResponse hours = response.Areas.Single(a => a.Area == "Hours");
        hours.State.Should().Be("Reviewed");
        hours.ReviewedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ASeededRowEditedLater_StaysReviewedAfterFurtherEdits()
    {
        SeedRegistrationHours();
        UpsertStudioHoursHandler upsert = new(_db, _tenant);

        await upsert.Handle(new UpsertStudioHoursCommand(
            [new StudioHoursEntryDto(DayOfWeek.Monday, new TimeSpan(10, 0, 0), new TimeSpan(19, 0, 0), true)]), default);
        await upsert.Handle(new UpsertStudioHoursCommand(
            [new StudioHoursEntryDto(DayOfWeek.Saturday, new TimeSpan(10, 0, 0), new TimeSpan(14, 0, 0), true)]), default);

        (await States())["Hours"].Should().Be("Reviewed");
    }

    [Fact]
    public async Task ConfirmingTheDefaults_MarksThemReviewed_AndKeepsTheFirstConfirmation()
    {
        SeedRegistrationHours();
        ConfirmStudioHoursHandler confirm = new(_db, _tenant, new FixedTimeProvider(Now));

        await confirm.Handle(new ConfirmStudioHoursCommand(), default);
        await new ConfirmStudioHoursHandler(_db, _tenant, new FixedTimeProvider(Now.AddDays(1)))
            .Handle(new ConfirmStudioHoursCommand(), default);

        SetupAreaResponse hours = (await Read()).Areas.Single(a => a.Area == "Hours");
        hours.State.Should().Be("Reviewed");
        hours.ReviewedAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task ConfirmingHours_ThatDontExist_IsRefused_SoAMissingAreaCantBeSilenced()
    {
        Func<Task> act = () => new ConfirmStudioHoursHandler(_db, _tenant, new FixedTimeProvider(Now))
            .Handle(new ConfirmStudioHoursCommand(), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        (await States())["Hours"].Should().Be("NotConfigured");
    }

    [Fact]
    public async Task AreasComeBackInAFixedOrder()
    {
        (await Read()).Areas.Select(a => a.Area).Should().Equal(
            "Artists", "Services", "PortfolioPhotos", "CoverPhoto", "Description", "Logo", "BookingPage", "DepositRules", "Hours", "PayModel",
            "Contact");
    }

    // STUDIO-PAGE (22 Dec 2026): the four steps that make the public page worth sharing.
    [Theory]
    [InlineData("CoverPhoto")]
    [InlineData("Description")]
    [InlineData("Logo")]
    public async Task APublicPageSetting_TicksOffItsOwnAreaOnly_AndGoesBackWhenCleared(string area)
    {
        Studio studio = _db.Studios.Single(s => s.Id == _studioId);
        void Set(string? value)
        {
            if (area == "CoverPhoto") studio.CoverImageUrl = value;
            else if (area == "Description") studio.Description = value;
            else studio.LogoUrl = value;
            _db.SaveChanges();
        }
        Dictionary<string, string> before = await States();

        Set("something");
        Dictionary<string, string> after = await States();
        after[area].Should().Be("Reviewed");
        after.Where(kv => kv.Key != area).Should().Equal(before.Where(kv => kv.Key != area));

        Set(null);
        (await States()).Should().Equal(before);
    }

    [Fact]
    public async Task PortfolioPhotos_AreDoneAtSix_CountingOnlyArtistsWithAPublicPage()
    {
        Artist shown = new() { StudioId = _studioId, FirstName = "A", LastName = "B", Email = "a@b.test" };
        shown.SetSlug("a-b");
        Artist withoutPage = new() { StudioId = _studioId, FirstName = "C", LastName = "D", Email = "c@d.test" };
        _db.Artists.AddRange(shown, withoutPage);
        void AddPhotos(Artist artist, int count) => _db.PortfolioImages.AddRange(Enumerable.Range(0, count)
            .Select(i => new PortfolioImage { StudioId = _studioId, ArtistId = artist.Id, ImageUrl = $"{artist.FirstName}{i}" }));

        AddPhotos(shown, 5);
        AddPhotos(withoutPage, 5);
        _db.SaveChanges();
        (await States())["PortfolioPhotos"].Should().Be("NotConfigured", "5 photos can be seen; the other 5 have no page to be on");

        AddPhotos(shown, 1);
        _db.SaveChanges();
        (await States())["PortfolioPhotos"].Should().Be("Reviewed");
    }

    // OWNER-DASHBOARD (21 Dec 2026): "Share your booking page" is done once the owner copied the link, downloaded
    // the QR code or pressed Done, and the first time is kept.
    [Fact]
    public async Task MarkingTheBookingPageShared_MarksItReviewed_AndKeepsTheFirstTime()
    {
        SetupAreaResponse before = (await Read()).Areas.Single(a => a.Area == "BookingPage");
        before.State.Should().Be("NotConfigured");
        before.ReviewedAt.Should().BeNull();

        await new MarkBookingPageSharedHandler(_db, _tenant, new FixedTimeProvider(Now)).Handle(new MarkBookingPageSharedCommand(), default);
        await new MarkBookingPageSharedHandler(_db, _tenant, new FixedTimeProvider(Now.AddDays(2)))
            .Handle(new MarkBookingPageSharedCommand(), default);

        SetupAreaResponse after = (await Read()).Areas.Single(a => a.Area == "BookingPage");
        after.State.Should().Be("Reviewed");
        after.ReviewedAt.Should().Be(Now.UtcDateTime, "sharing again doesn't move the first time");
        _db.Studios.Single(s => s.Id == _studioId).BookingPageSharedAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task MarkingTheBookingPageShared_ChangesNoOtherArea()
    {
        SeedRegistrationHours();
        Dictionary<string, string> before = await States();

        await new MarkBookingPageSharedHandler(_db, _tenant, new FixedTimeProvider(Now)).Handle(new MarkBookingPageSharedCommand(), default);

        Dictionary<string, string> after = await States();
        after.Where(kv => kv.Key != "BookingPage").Should().Equal(before.Where(kv => kv.Key != "BookingPage"));
    }

    [Fact]
    public async Task MarkingTheBookingPageShared_ForAStudioThatIsntThere_IsNotFound()
    {
        ICurrentTenant elsewhere = Substitute.For<ICurrentTenant>();
        elsewhere.StudioId.Returns(Guid.NewGuid());

        Func<Task> act = () => new MarkBookingPageSharedHandler(_db, elsewhere, new FixedTimeProvider(Now))
            .Handle(new MarkBookingPageSharedCommand(), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.Studios.Single(s => s.Id == _studioId).BookingPageSharedAt.Should().BeNull();
    }

    // C04 (22 Nov 2026). The tenant half is pinned in OwnerDashboardIntegrationTests (this fake applies no filters).
    [Fact]
    public async Task Services_OnlyAnActiveServiceCounts()
    {
        _db.Services.Add(new Service { StudioId = _studioId, Name = "Retired", DurationMinutes = 60, IsActive = false });
        _db.SaveChanges();
        (await States())["Services"].Should().Be("NotConfigured", "the booking form offers no inactive service");

        _db.Services.Add(new Service { StudioId = _studioId, Name = "Session", DurationMinutes = 120, IsActive = true });
        _db.SaveChanges();
        (await States())["Services"].Should().Be("Reviewed");
    }

    // ── helpers ─────────────────────────────────────────────────────────────

    /// <summary>What a new studio is given (NewStudio): Mon–Fri 09:00–18:00, nothing confirmed.</summary>
    private void SeedRegistrationHours()
    {
        foreach (DayOfWeek day in new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday })
        {
            _db.StudioHours.Add(new StudioHours { StudioId = _studioId, DayOfWeek = day, StartTime = new TimeSpan(9, 0, 0), EndTime = new TimeSpan(18, 0, 0) });
        }
        _db.SaveChanges();
    }

    private Task<SetupReadinessResponse> Read() =>
        new GetSetupReadinessHandler(_db, _tenant).Handle(new GetSetupReadinessQuery(), default);

    private async Task<Dictionary<string, string>> States() =>
        (await Read()).Areas.ToDictionary(a => a.Area, a => a.State);
}
