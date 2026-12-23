using FluentAssertions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Common;

/// <summary>
/// STUDIO-ARTIST-BOOK (23 Dec 2026): who can be booked, which studios are shown to someone who is browsing, and the
/// schedule a new artist starts with. The same rules against real MySQL are in BookableStudioEndpointTests.
/// </summary>
public class BookableStudioTests
{
    private const double Lat = 41.3275;
    private const double Lng = 19.8187;

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _studioId = Guid.NewGuid();

    private Artist SeedArtist(Guid studioId, bool isActive = true, bool deleted = false, string? slug = null)
    {
        Artist artist = new()
        {
            StudioId = studioId,
            FirstName = "Any",
            LastName = "Artist",
            Email = $"{Guid.NewGuid():N}@artist.test",
            IsActive = isActive,
            DeletedAt = deleted ? DateTime.UtcNow : null,
        };
        if (slug is not null) artist.SetSlug(slug);
        _db.Artists.Add(artist);
        _db.SaveChanges();
        return artist;
    }

    private void SeedDay(Artist artist, DayOfWeek day, bool isAvailable = true, bool deleted = false)
    {
        _db.ArtistSchedules.Add(new ArtistSchedule
        {
            StudioId = artist.StudioId,
            ArtistId = artist.Id,
            DayOfWeek = day,
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(18),
            IsAvailable = isAvailable,
            DeletedAt = deleted ? DateTime.UtcNow : null,
        });
        _db.SaveChanges();
    }

    private void SeedHours(Guid studioId, DayOfWeek day, int from, int to, bool isOpen = true, bool deleted = false)
    {
        _db.StudioHours.Add(new StudioHours
        {
            StudioId = studioId,
            DayOfWeek = day,
            StartTime = TimeSpan.FromHours(from),
            EndTime = TimeSpan.FromHours(to),
            IsOpen = isOpen,
            DeletedAt = deleted ? DateTime.UtcNow : null,
        });
        _db.SaveChanges();
    }

    private Studio SeedStudio(bool listed = true, bool isActive = true, bool isPublished = true)
    {
        Studio studio = new()
        {
            Id = _studioId,
            Name = "Ink",
            Slug = "ink",
            City = "Tirana",
            Latitude = Lat,
            Longitude = Lng,
            IsActive = isActive,
            IsPublished = isPublished,
            ListedOnDiscover = listed,
        };
        _db.Studios.Add(studio);
        _db.SaveChanges();
        return studio;
    }

    // ── Can anyone be booked? ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task CanBeBooked_WithoutAnArtist_IsFalse() =>
        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();

    [Fact]
    public async Task CanBeBooked_ArtistWithoutASchedule_IsFalse()
    {
        SeedArtist(_studioId);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();
    }

    [Fact]
    public async Task CanBeBooked_EveryDayOff_IsFalse()
    {
        Artist artist = SeedArtist(_studioId);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>()) SeedDay(artist, day, isAvailable: false);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();
    }

    [Fact]
    public async Task CanBeBooked_OneWorkingDay_IsTrue()
    {
        Artist artist = SeedArtist(_studioId);
        SeedDay(artist, DayOfWeek.Monday, isAvailable: false);
        SeedDay(artist, DayOfWeek.Saturday);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeTrue();
        (await _db.CanBeBookedAsync(_studioId, artist.Id, default)).Should().BeTrue();
    }

    [Fact]
    public async Task CanBeBooked_ADeletedWorkingDay_DoesNotCount()
    {
        SeedDay(SeedArtist(_studioId), DayOfWeek.Monday, deleted: true);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task CanBeBooked_AnInactiveOrDeletedArtist_DoesNotCount(bool isActive, bool deleted)
    {
        SeedDay(SeedArtist(_studioId, isActive, deleted), DayOfWeek.Monday);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();
    }

    [Fact]
    public async Task CanBeBooked_AnotherStudiosArtist_NeverMakesThisOneBookable()
    {
        Artist elsewhere = SeedArtist(Guid.NewGuid());
        SeedDay(elsewhere, DayOfWeek.Monday);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeFalse();
        (await _db.CanBeBookedAsync(_studioId, elsewhere.Id, default)).Should().BeFalse();
    }

    [Fact]
    public async Task CanBeBooked_WithTwoArtists_AnswersForTheStudioAndForEachOne()
    {
        Artist working = SeedArtist(_studioId);
        Artist withoutHours = SeedArtist(_studioId);
        SeedDay(working, DayOfWeek.Monday);

        (await _db.CanBeBookedAsync(_studioId, null, default)).Should().BeTrue();
        (await _db.CanBeBookedAsync(_studioId, working.Id, default)).Should().BeTrue();
        (await _db.CanBeBookedAsync(_studioId, withoutHours.Id, default)).Should().BeFalse();
    }

    // ── The schedule a new artist starts with ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task NewArtist_GetsTheStudiosOpenDays_AndNoOthers()
    {
        SeedHours(_studioId, DayOfWeek.Monday, 9, 18);
        SeedHours(_studioId, DayOfWeek.Saturday, 10, 14);
        SeedHours(_studioId, DayOfWeek.Sunday, 9, 18, isOpen: false);
        SeedHours(_studioId, DayOfWeek.Friday, 9, 18, deleted: true);
        SeedHours(Guid.NewGuid(), DayOfWeek.Tuesday, 7, 23);
        Artist artist = SeedArtist(_studioId);

        await _db.AddStudioHoursAsScheduleAsync(artist, default);
        await _db.SaveChangesAsync();

        _db.ArtistSchedules.Should().OnlyContain(s => s.ArtistId == artist.Id && s.StudioId == _studioId && s.IsAvailable);
        _db.ArtistSchedules.OrderBy(s => s.DayOfWeek).Select(s => new { s.DayOfWeek, s.StartTime, s.EndTime }).Should().Equal(
            new { DayOfWeek = DayOfWeek.Monday, StartTime = TimeSpan.FromHours(9), EndTime = TimeSpan.FromHours(18) },
            new { DayOfWeek = DayOfWeek.Saturday, StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(14) });
    }

    [Fact]
    public async Task NewArtist_InAStudioWithNoOpenDay_StartsWithoutASchedule()
    {
        SeedHours(_studioId, DayOfWeek.Monday, 9, 18, isOpen: false);
        Artist artist = SeedArtist(_studioId);

        await _db.AddStudioHoursAsScheduleAsync(artist, default);
        await _db.SaveChangesAsync();

        _db.ArtistSchedules.Should().BeEmpty();
    }

    // ── Where people browse ───────────────────────────────────────────────────────────────────────────────

    /// <summary>Discover's Studios tab, the Studio Map and the sitemap, in that order.</summary>
    private async Task<bool[]> ShownAsync()
    {
        List<NearbyStudioResponse> nearby = await new GetNearbyStudiosHandler(_db).Handle(new GetNearbyStudiosQuery(Lat, Lng, 50), default);
        List<StudioMapItemResponse> map = await new GetStudioMapHandler(_db).Handle(new GetStudioMapQuery(), default);
        List<SitemapUrlEntry> sitemap = await new GetSitemapUrlsHandler(_db).Handle(new GetSitemapUrlsQuery(), default);
        return [nearby.Any(s => s.StudioId == _studioId), map.Any(s => s.Id == _studioId), sitemap.Any(u => u.Path == "/s/ink")];
    }

    [Fact]
    public async Task AStudio_IsShownOnceItHasAnArtist_AndNotBefore()
    {
        SeedStudio();
        (await ShownAsync()).Should().Equal(false, false, false);

        // Working hours don't matter here: the studio has someone to look at, even if nobody can be booked yet.
        SeedArtist(_studioId, slug: "ana");
        (await ShownAsync()).Should().Equal(true, true, true);
    }

    [Fact]
    public async Task AStudio_WhoseArtistLeft_IsNoLongerShown()
    {
        SeedStudio();
        Artist artist = SeedArtist(_studioId, slug: "ana");
        artist.DeletedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        (await ShownAsync()).Should().Equal(false, false, false);
    }

    [Fact]
    public async Task OnlyAnArtistOfThisStudioWithAPage_Counts()
    {
        SeedStudio();
        SeedArtist(_studioId, isActive: false, slug: "gone");
        SeedArtist(_studioId, slug: null);
        SeedArtist(Guid.NewGuid(), slug: "elsewhere");

        (await ShownAsync()).Should().Equal(false, false, false);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task AnArtist_DoesNotOverruleTheOwnersSwitch_OrAClosedOrUnpublishedStudio(bool listed, bool isActive, bool isPublished)
    {
        SeedStudio(listed, isActive, isPublished);
        SeedArtist(_studioId, slug: "ana");

        (await ShownAsync()).Should().Equal(false, false, false);
    }

    // ── The public pages ──────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ThePublicPages_OfferBooking_OnlyForSomeoneWithWorkingHours()
    {
        SeedStudio();
        Artist working = SeedArtist(_studioId, slug: "ana");
        SeedArtist(_studioId, slug: "ben");
        (await StudioPageAsync()).ShowBookingCta.Should().BeFalse();

        SeedDay(working, DayOfWeek.Monday);

        (await StudioPageAsync()).ShowBookingCta.Should().BeTrue();
        (await ArtistPageAsync("ana")).ShowBookingCta.Should().BeTrue();
        (await ArtistPageAsync("ben")).ShowBookingCta.Should().BeFalse("only the other artist has working hours");
    }

    [Fact]
    public async Task TheArtistPage_CarriesTheStudiosCityAndTimezone()
    {
        SeedStudio().Timezone = "Europe/Tirane";
        SeedArtist(_studioId, slug: "ana");
        await _db.SaveChangesAsync();

        PublicArtistResponse page = await ArtistPageAsync("ana");

        page.StudioCity.Should().Be("Tirana");
        page.StudioTimezone.Should().Be("Europe/Tirane");
    }

    [Fact]
    public async Task TheStudioPage_ShowsHoursOnceTheOwnerReviewedThem_AndClosedDatesAlways()
    {
        Studio studio = SeedStudio();
        SeedHours(_studioId, DayOfWeek.Monday, 9, 18);
        DateTime today = DateTime.UtcNow.Date;
        _db.StudioClosures.Add(new StudioClosure { StudioId = _studioId, StartDate = today.AddDays(3), EndDate = today.AddDays(4) });
        await _db.SaveChangesAsync();

        PublicStudioResponse before = await StudioPageAsync();
        before.Hours.Should().BeEmpty("nobody has looked at the hours registration set");
        before.UpcomingClosures.Should().ContainSingle();

        studio.HoursReviewedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        PublicStudioResponse after = await StudioPageAsync();
        after.Hours.Should().ContainSingle(h => h.DayOfWeek == DayOfWeek.Monday);
        after.UpcomingClosures.Should().ContainSingle();
    }

    private async Task<PublicStudioResponse> StudioPageAsync() =>
        (await new GetPublicStudioHandler(_db, TimeProvider.System).Handle(new GetPublicStudioQuery("ink"), default))!;

    private async Task<PublicArtistResponse> ArtistPageAsync(string slug) =>
        (await new GetPublicArtistHandler(_db).Handle(new GetPublicArtistQuery(slug, null), default))!;
}
