using FluentAssertions;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Public;

public class GetPublicStudioHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    // Late on a UTC evening: in studios east of Greenwich it is already the next day.
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 23, 30, 0, TimeSpan.Zero);

    private GetPublicStudioHandler CreateSut() => new(_db, new FixedTimeProvider(Now));

    private static Studio MakeStudio(string slug = "test-studio", bool active = true) => new()
    {
        Name = "Test Studio",
        Slug = slug,
        City = "Porto",
        Latitude = 41.1579,
        Longitude = -8.6291,
        IsActive = active,
        PhoneNumber = "+351 912 000 000",
        // Legacy free-text column — kept in the DB per the zero-downtime migration
        // convention, but no longer read by the public response (see SocialAccountLink
        // and the Handle_ActiveStudio_ReturnsContactFieldsAndVerifiedSocialLinks test).
        InstagramHandle = "teststudio",
    };

    private static Artist MakeArtist(Guid studioId, string slug)
    {
        Artist artist = new()
        {
            StudioId = studioId,
            FirstName = "Ana",
            LastName = "Sousa",
            Email = $"{slug}@test.com",
            Specializations = [TattooStyle.Blackwork],
        };
        artist.SetSlug(slug);
        return artist;
    }

    private async Task AddPortfolioImages(Artist artist, List<string> urls)
    {
        foreach (string url in urls)
            _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = artist.StudioId, ImageUrl = url });
        await _db.SaveChangesAsync();
    }

    private async Task AddCategorizedPortfolioImage(Artist artist, string url, string? category, DateTime createdAt)
    {
        _db.PortfolioImages.Add(new PortfolioImage
        {
            ArtistId = artist.Id,
            StudioId = artist.StudioId,
            ImageUrl = url,
            Category = category,
            CreatedAt = createdAt,
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Handle_ActiveStudio_ReturnsItsCountryCodeSoGuestFormsCanDefaultThePhonePrefix()
    {
        Studio studio = MakeStudio();
        studio.CountryCode = "PT";
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result.Should().NotBeNull();
        result!.CountryCode.Should().Be("PT");
    }

    // The website embed honours the studio's branding switch (14 Nov 2026), so the public response carries it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_ActiveStudio_CarriesItsPlatformBrandingSwitch(bool show)
    {
        Studio studio = MakeStudio();
        studio.UpdateBranding(show);
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.ShowPlatformBranding.Should().Be(show);
    }

    // The response is anonymous: it may say what to render, never what the studio is entitled to or pays for.
    // A field like these would put a customer's commercial terms on a public endpoint (Desktop, 14 Nov 2026).
    [Fact]
    public void ThePublicResponse_CarriesNoPlanOrEntitlementFields()
    {
        string[] forbidden = ["allow", "plan", "subscription", "entitle", "tier", "price", "billing", "trial"];

        IEnumerable<string> names = typeof(PublicStudioResponse).GetProperties().Select(p => p.Name.ToLowerInvariant());

        names.Where(n => forbidden.Any(n.Contains)).Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_UnknownSlug_ReturnsNull()
    {
        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("no-such-studio"), default);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Handle_InactiveStudio_ReturnsNull()
    {
        _db.Studios.Add(MakeStudio(active: false));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Handle_UnpublishedSoloStudio_ReturnsNull()
    {
        Studio studio = MakeStudio();
        studio.IsSolo = true;
        studio.IsPublished = false;
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result.Should().BeNull();
    }

    [Fact]
    public async Task Handle_ActiveStudio_ReturnsStudioWithContactFields()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result.Should().NotBeNull();
        result!.PhoneNumber.Should().Be("+351 912 000 000");
        result.Latitude.Should().Be(41.1579);
        result.Longitude.Should().Be(-8.6291);
    }

    [Fact]
    public async Task Handle_VerifiedSocialLink_ReturnedInSocialLinksNotLegacyField()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.SocialAccountLinks.Add(new SocialAccountLink
        {
            StudioId = studio.Id,
            SubjectType = SocialLinkSubjectType.Studio,
            SubjectId = studio.Id,
            Platform = SocialPlatform.Instagram,
            Handle = "teststudio",
            IsVerified = true,
        });
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.SocialLinks.Should().ContainSingle(s =>
            s.Platform == "Instagram" && s.Handle == "teststudio" && s.IsVerified);
    }

    [Fact]
    public async Task Handle_NoSocialLinks_SocialLinksIsEmpty()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.SocialLinks.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_StudioWithNoReviews_ReturnsNullAverageRatingAndZeroCount()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.AverageRating.Should().BeNull();
        result.ReviewCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_StudioWithReviews_ReturnsCorrectAggregates()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.Reviews.Add(Review.ForStudio(studio.Id, Guid.NewGuid(), Guid.NewGuid(), "Alice", 5, "Great!"));
        _db.Reviews.Add(Review.ForStudio(studio.Id, Guid.NewGuid(), Guid.NewGuid(), "Bob", 3, "OK."));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.AverageRating.Should().Be(4.0m);
        result.ReviewCount.Should().Be(2);
    }

    [Fact]
    public async Task Handle_ArtistWithReviews_PerArtistAggregatesAreCorrect()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        Artist artist = MakeArtist(studio.Id, "ana-sousa");
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();

        _db.Reviews.Add(Review.ForArtist(artist.Id, Guid.NewGuid(), Guid.NewGuid(), "C", 4, "Nice."));
        _db.Reviews.Add(Review.ForArtist(artist.Id, Guid.NewGuid(), Guid.NewGuid(), "D", 2, "Meh."));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        PublicArtistSummary? summary = result!.Artists.FirstOrDefault(a => a.Slug == "ana-sousa");
        summary.Should().NotBeNull();
        summary!.AverageRating.Should().Be(3.0m);
        summary.ReviewCount.Should().Be(2);
    }

    [Fact]
    public async Task Handle_ArtistWithNoReviews_AverageRatingIsNullAndCountIsZero()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.Artists.Add(MakeArtist(studio.Id, "no-reviews-artist"));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        PublicArtistSummary? summary = result!.Artists.Single();
        summary.AverageRating.Should().BeNull();
        summary.ReviewCount.Should().Be(0);
    }

    [Fact]
    public async Task Handle_GalleryImages_MaxNineRoundRobin()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        // Artist A: 3 images; Artist B: 3 images; Artist C: 3 images → 9 total
        Artist artistA = MakeArtist(studio.Id, "artist-a");
        Artist artistB = MakeArtist(studio.Id, "artist-b");
        Artist artistC = MakeArtist(studio.Id, "artist-c");
        _db.Artists.AddRange(artistA, artistB, artistC);
        await _db.SaveChangesAsync();
        await AddPortfolioImages(artistA, ["a1", "a2", "a3"]);
        await AddPortfolioImages(artistB, ["b1", "b2", "b3"]);
        await AddPortfolioImages(artistC, ["c1", "c2", "c3"]);

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().HaveCount(9);
        // Round-robin: first pass picks index 0 from each artist
        result.GalleryImages.Should().Contain("a1").And.Contain("b1").And.Contain("c1");
    }

    [Fact]
    public async Task Handle_GalleryImages_CappedAtNineEvenWithMoreAvailable()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        // 4 artists × 3 images = 12 available; gallery should cap at 9
        for (int i = 0; i < 4; i++)
        {
            Artist a = MakeArtist(studio.Id, $"artist-{i}");
            _db.Artists.Add(a);
            await _db.SaveChangesAsync();
            await AddPortfolioImages(a, [$"img-{i}-1", $"img-{i}-2", $"img-{i}-3"]);
        }

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().HaveCount(9);
    }

    [Fact]
    public async Task Handle_NoArtistsHavePortfolioImages_GalleryIsEmpty()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.Artists.Add(MakeArtist(studio.Id, "artist-no-images"));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_NormalArtists_AllReturnedWithDistinctIds()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.Artists.Add(MakeArtist(studio.Id, "artist-x"));
        _db.Artists.Add(MakeArtist(studio.Id, "artist-y"));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Artists.Should().HaveCount(2);
        result.Artists.Select(a => a.ArtistId).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Handle_DeletedArtists_NotIncludedInResponse()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        Artist active = MakeArtist(studio.Id, "active-artist");
        Artist deleted = MakeArtist(studio.Id, "deleted-artist");
        deleted.DeletedAt = DateTime.UtcNow;

        _db.Artists.Add(active);
        _db.Artists.Add(deleted);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Artists.Should().ContainSingle(a => a.Slug == "active-artist");
        result.Artists.Should().NotContain(a => a.Slug == "deleted-artist");
    }

    [Fact]
    public async Task Handle_GalleryImages_PrefersNonDesignOverDesignImages()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        Artist artist = MakeArtist(studio.Id, "artist-a");
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();

        DateTime now = DateTime.UtcNow;
        await AddCategorizedPortfolioImage(artist, "fresh-1", "fresh", now.AddMinutes(-1));
        await AddCategorizedPortfolioImage(artist, "fresh-2", "fresh", now.AddMinutes(-2));
        await AddCategorizedPortfolioImage(artist, "design-1", "design", now);
        await AddCategorizedPortfolioImage(artist, "design-2", "design", now.AddMinutes(-3));

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().HaveCount(3);
        result.GalleryImages.Should().Contain(["fresh-1", "fresh-2", "design-1"]);
        result.GalleryImages.Should().NotContain("design-2");
    }

    // STUDIO-PAGE (22 Dec 2026): a one-artist studio could never show more than 3 photos.
    [Fact]
    public async Task Handle_GalleryImages_OneArtistFillsAllNine_NewestFirst()
    {
        Artist artist = await SeedStudioWithArtists("artist-a");
        await AddPhotos(artist, "a", 12);

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().Equal(Enumerable.Range(1, 9).Select(i => $"a{i}"));
    }

    [Fact]
    public async Task Handle_GalleryImages_TwoArtists_TakeTurns()
    {
        Artist first = await SeedStudioWithArtists("artist-a", "artist-b");
        Artist second = _db.Artists.Single(a => a.Slug == "artist-b");
        await AddPhotos(first, "a", 12);
        await AddPhotos(second, "b", 12);

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        string leader = result!.Artists[0].Slug == "artist-a" ? "a" : "b";
        string other = leader == "a" ? "b" : "a";
        result.GalleryImages.Should().Equal(
            $"{leader}1", $"{other}1", $"{leader}2", $"{other}2", $"{leader}3", $"{other}3", $"{leader}4", $"{other}4", $"{leader}5");
    }

    [Fact]
    public async Task Handle_PreviewImages_AreTheArtistsFourNewestPhotos_WithNoSketchAmongThem()
    {
        Artist artist = await SeedStudioWithArtists("artist-a");
        await AddPhotos(artist, "a", 6);
        await AddCategorizedPortfolioImage(artist, "sketch", PortfolioImageCategory.Design, DateTime.UtcNow.AddHours(1));

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Artists.Single().PreviewImages.Should().Equal("a1", "a2", "a3", "a4");
        result.GalleryImages.Should().HaveCount(6).And.NotContain("sketch");
    }

    [Fact]
    public async Task Handle_PreviewImages_FewPhotos_SketchesFollowThem_AndAnArtistWithNoneHasAnEmptyList()
    {
        Artist artist = await SeedStudioWithArtists("artist-a", "artist-b");
        await AddPhotos(artist, "a", 1);
        for (int i = 1; i <= 4; i++)
            await AddCategorizedPortfolioImage(artist, $"sketch{i}", PortfolioImageCategory.Design, DateTime.UtcNow.AddHours(-i));

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Artists.Single(a => a.Slug == "artist-a").PreviewImages.Should().Equal("a1", "sketch1", "sketch2");
        result.Artists.Single(a => a.Slug == "artist-b").PreviewImages.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_Logo_PassesThrough_AndIsNullWithoutOne()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        (await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default))!.LogoUrl.Should().BeNull();

        studio.LogoUrl = "https://cdn.test/logo.png";
        await _db.SaveChangesAsync();

        (await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default))!.LogoUrl.Should().Be("https://cdn.test/logo.png");
    }

    // Days are the studio's own; the window starts yesterday because its today can still be yesterday in UTC.
    [Fact]
    public async Task Handle_UpcomingClosures_FromYesterdayToSixtyDays_InOrder_WithoutDeletedOnesOrOtherStudios()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        DateTime today = Now.UtcDateTime.Date;
        StudioClosure Closure(Guid studioId, int from, int to, bool deleted = false) => new()
        {
            StudioId = studioId,
            StartDate = today.AddDays(from),
            EndDate = today.AddDays(to),
            Reason = "Private reason",
            DeletedAt = deleted ? DateTime.UtcNow : null,
        };
        _db.StudioClosures.AddRange(
            Closure(studio.Id, 58, 90),
            Closure(studio.Id, -5, -1),
            Closure(studio.Id, 3, 4),
            Closure(studio.Id, -4, -2),
            Closure(studio.Id, 63, 64),
            Closure(studio.Id, 10, 12, deleted: true),
            Closure(Guid.NewGuid(), 5, 6));
        await _db.SaveChangesAsync();

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        DateOnly day = DateOnly.FromDateTime(today);
        result!.UpcomingClosures.Should().Equal(
            new PublicStudioClosureResponse(day.AddDays(-5), day.AddDays(-1)),
            new PublicStudioClosureResponse(day.AddDays(3), day.AddDays(4)),
            new PublicStudioClosureResponse(day.AddDays(58), day.AddDays(90)));
    }

    [Fact]
    public async Task Handle_UpcomingClosures_AtMostFive_AndEmptyWithoutAny()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        (await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default))!.UpcomingClosures.Should().BeEmpty();

        DateTime today = Now.UtcDateTime.Date;
        for (int i = 1; i <= 7; i++)
            _db.StudioClosures.Add(new StudioClosure { StudioId = studio.Id, StartDate = today.AddDays(i * 2), EndDate = today.AddDays(i * 2), Reason = "x" });
        await _db.SaveChangesAsync();

        PublicStudioResponse? result = await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.UpcomingClosures.Should().HaveCount(5);
        result.UpcomingClosures![0].StartDate.Should().Be(DateOnly.FromDateTime(today.AddDays(2)));
    }

    // The owner writes the reason for their own team ("Ana's surgery"). A field added here later would publish it.
    [Fact]
    public void ThePublicClosure_IsTwoDatesAndNothingElse() =>
        typeof(PublicStudioClosureResponse).GetProperties().Select(p => (p.Name, p.PropertyType))
            .Should().BeEquivalentTo([("StartDate", typeof(DateOnly)), ("EndDate", typeof(DateOnly))]);

    /// <summary>The studio with these artists; returns the first.</summary>
    private async Task<Artist> SeedStudioWithArtists(params string[] slugs)
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        List<Artist> artists = slugs.Select(slug => MakeArtist(studio.Id, slug)).ToList();
        _db.Artists.AddRange(artists);
        await _db.SaveChangesAsync();
        return artists[0];
    }

    /// <summary>{prefix}1 is the newest.</summary>
    private async Task AddPhotos(Artist artist, string prefix, int count)
    {
        for (int i = 1; i <= count; i++)
            await AddCategorizedPortfolioImage(artist, $"{prefix}{i}", null, DateTime.UtcNow.AddMinutes(-i));
    }

    [Fact]
    public async Task Handle_GalleryImages_ArtistWithOnlyDesignImages_FallsBackToDesigns()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        Artist artist = MakeArtist(studio.Id, "artist-a");
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();

        DateTime now = DateTime.UtcNow;
        await AddCategorizedPortfolioImage(artist, "design-1", "design", now);
        await AddCategorizedPortfolioImage(artist, "design-2", "design", now.AddMinutes(-1));
        await AddCategorizedPortfolioImage(artist, "design-3", "design", now.AddMinutes(-2));

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.GalleryImages.Should().HaveCount(3);
        result.GalleryImages.Should().Contain(["design-1", "design-2", "design-3"]);
    }

    [Fact]
    public async Task Handle_StudioWithHours_ReturnsHoursOrderedByDayOfWeek()
    {
        Studio studio = MakeStudio();
        studio.HoursReviewedAt = Now.UtcDateTime;
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.StudioHours.Add(new StudioHours
        {
            StudioId = studio.Id,
            DayOfWeek = DayOfWeek.Friday,
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(18),
            IsOpen = true,
        });
        _db.StudioHours.Add(new StudioHours
        {
            StudioId = studio.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartTime = TimeSpan.FromHours(10),
            EndTime = TimeSpan.FromHours(17),
            IsOpen = true,
        });
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Hours.Should().HaveCount(2);
        result.Hours[0].DayOfWeek.Should().Be(DayOfWeek.Monday);
        result.Hours[1].DayOfWeek.Should().Be(DayOfWeek.Friday);
    }

    [Fact]
    public async Task Handle_StudioWithNoHours_HoursIsEmpty()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Hours.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_ActiveStudio_ReturnsTimezone()
    {
        Studio studio = MakeStudio();
        studio.Timezone = "America/New_York";
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.Timezone.Should().Be("America/New_York");
    }

    [Fact]
    public async Task Handle_StudioWithAddress_ReturnsAddressFields()
    {
        Studio studio = MakeStudio();
        studio.AddressLine1 = "Rua das Flores 10";
        studio.AddressLine2 = "2nd Floor";
        studio.PostalCode = "4000-123";
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.AddressLine1.Should().Be("Rua das Flores 10");
        result.AddressLine2.Should().Be("2nd Floor");
        result.PostalCode.Should().Be("4000-123");
    }

    [Fact]
    public async Task Handle_StudioPredatingAddressFeature_ReturnsNullAddressWithoutThrowing()
    {
        Studio studio = MakeStudio();
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        PublicStudioResponse? result =
            await CreateSut().Handle(new GetPublicStudioQuery("test-studio"), default);

        result!.AddressLine1.Should().BeNull();
        result.AddressLine2.Should().BeNull();
        result.PostalCode.Should().BeNull();
    }
}

