using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Public;

public class GetPortfolioFeedHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private GetPortfolioFeedHandler CreateSut(long viewCountPerArtist = 10L)
    {
        RedisValue[] redisValues = Enumerable.Repeat((RedisValue)viewCountPerArtist, 100).ToArray();
        IDatabase redisDb = Substitute.For<IDatabase>();
        redisDb.StringGetAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>())
               .Returns(_ => Task.FromResult(redisValues));

        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(redisDb);

        return new GetPortfolioFeedHandler(_db, redis);
    }

    private async Task<Artist> SeedArtist(Guid studioId, string slug, string email, IReadOnlyList<string> imageUrls)
    {
        Artist artist = new() { StudioId = studioId, FirstName = slug, LastName = "Test", Email = email };
        artist.SetSlug(slug);
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();

        foreach (string url in imageUrls)
            _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = url });
        await _db.SaveChangesAsync();

        return artist;
    }

    /// <summary>FEED-500-ON-LEAVING: a visitor who leaves cancels the query. ExceptionHandlingMiddleware knows an
    /// OperationCanceledException as a closed request; wrapped in an AggregateException it was logged as an error.</summary>
    [Fact]
    public async Task AVisitorWhoLeaves_IsACancelledRequest_AlsoWithTheirLocation()
    {
        using CancellationTokenSource gone = new();
        await gone.CancelAsync();

        // Caught by hand: FluentAssertions looks inside an AggregateException, and the difference is what counts here.
        Exception? thrown = await Record.ExceptionAsync(
            () => CreateSut().Handle(new GetPortfolioFeedQuery(38.7, -9.1, 50, 1), gone.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(thrown);
    }

    [Fact]
    public async Task Returns_images_for_artists_with_portfolio()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        await SeedArtist(studioId, "ana-lima", "a@x.com", ["img1.jpg", "img2.jpg"]);
        await SeedArtist(studioId, "rui-costa", "r@x.com", ["img3.jpg", "img4.jpg"]);

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        result.Should().NotBeEmpty();
        result.Select(r => r.ArtistSlug).Distinct().Should().HaveCount(2);
    }

    [Fact]
    public async Task Returns_all_images_for_artist_with_large_portfolio()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Dark Ink", Slug = "dark-ink", City = "Porto", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        await SeedArtist(studioId, "maria-santos", "m@x.com", ["i1.jpg", "i2.jpg", "i3.jpg", "i4.jpg", "i5.jpg"]);

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, 10), CancellationToken.None)).Items;

        result.Where(r => r.ArtistSlug == "maria-santos").Should().HaveCount(5);
    }

    [Fact]
    public async Task Excludes_artist_whose_studio_is_inactive()
    {
        Guid activeStudioId = Guid.NewGuid();
        Guid inactiveStudioId = Guid.NewGuid();

        _db.Studios.Add(new Studio { Id = activeStudioId, Name = "Active Studio", Slug = "active", City = "Lisbon", Latitude = 38.7, Longitude = -9.1, IsActive = true });
        _db.Studios.Add(new Studio { Id = inactiveStudioId, Name = "Inactive Studio", Slug = "inactive", City = "Lisbon", Latitude = 38.7, Longitude = -9.1, IsActive = false });

        await SeedArtist(activeStudioId, "joao-silva", "j@x.com", ["img.jpg"]);
        await SeedArtist(inactiveStudioId, "pedro-lopes", "p@x.com", ["img2.jpg"]);

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "joao-silva");
    }

    [Fact]
    public async Task Excludes_artist_with_no_portfolio_images()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Minimal Studio", Slug = "minimal", City = "Lisbon", Latitude = 38.7, Longitude = -9.1, IsActive = true });

        await SeedArtist(studioId, "alice-ferreira", "af@x.com", ["img.jpg"]);
        // Bob has no portfolio images
        Artist bob = new() { StudioId = studioId, FirstName = "Bob", LastName = "Rodrigues", Email = "br@x.com" };
        bob.SetSlug("bob-rodrigues");
        _db.Artists.Add(bob);
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "alice-ferreira");
    }

    [Fact]
    public async Task Pagination_skips_correctly()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Big Studio", Slug = "big-studio", City = "Lisbon", Latitude = 38.7, Longitude = -9.1, IsActive = true });

        for (int i = 0; i < 10; i++)
            await SeedArtist(studioId, $"artist-{i}", $"a{i}@x.com", [$"img{i}.jpg"]);

        List<PortfolioImageResponse> page1 = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, 5), CancellationToken.None)).Items;

        List<PortfolioImageResponse> page2 = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 2, 5), CancellationToken.None)).Items;

        page1.Should().HaveCount(5);
        page2.Should().HaveCount(5);
        page1.Select(r => r.ImageUrl).Should().NotIntersectWith(page2.Select(r => r.ImageUrl));
    }

    [Fact]
    public async Task Returns_empty_when_no_artists_have_portfolio()
    {
        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Distance_filter_excludes_far_artists_when_location_provided()
    {
        Guid studioNearId = Guid.NewGuid();
        Guid studioFarId = Guid.NewGuid();

        _db.Studios.Add(new Studio { Id = studioNearId, Name = "Near Studio", Slug = "near", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });
        _db.Studios.Add(new Studio { Id = studioFarId, Name = "Far Studio", Slug = "far", City = "Berlin", Latitude = 52.5200, Longitude = 13.4050, IsActive = true });

        await SeedArtist(studioNearId, "near-artist", "n@x.com", ["n.jpg"]);
        await SeedArtist(studioFarId, "far-artist", "f@x.com", ["f.jpg"]);

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(38.7169, -9.1395, 50, 1), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "near-artist");
    }

    [Fact]
    public async Task Search_matches_style_substring()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "img.jpg", Style = "blackwork" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Search: "black"), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "ana-lima");
    }

    [Fact]
    public async Task Search_matches_artist_name_case_insensitively()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        await SeedArtist(studioId, "ana-lima", "a@x.com", ["img.jpg"]);
        await SeedArtist(studioId, "rui-costa", "r@x.com", ["img2.jpg"]);

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Search: "LIMA"), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "ana-lima");
    }

    [Fact]
    public async Task Search_matches_artist_specializations_when_style_does_not_match()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        artist.Specializations = [TattooStyle.Japanese];
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "img.jpg", Style = "blackwork" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Search: "japan"), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "ana-lima");
    }

    [Fact]
    public async Task Search_composes_with_location_filter_as_AND()
    {
        Guid studioNearId = Guid.NewGuid();
        Guid studioFarId = Guid.NewGuid();

        _db.Studios.Add(new Studio { Id = studioNearId, Name = "Near Studio", Slug = "near", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });
        _db.Studios.Add(new Studio { Id = studioFarId, Name = "Far Studio", Slug = "far", City = "Berlin", Latitude = 52.5200, Longitude = 13.4050, IsActive = true });

        Artist nearArtist = await SeedArtist(studioNearId, "near-artist", "n@x.com", []);
        Artist farArtist = await SeedArtist(studioFarId, "far-artist", "f@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = nearArtist.Id, StudioId = studioNearId, ImageUrl = "n.jpg", Style = "dragon" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = farArtist.Id, StudioId = studioFarId, ImageUrl = "f.jpg", Style = "dragon" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(38.7169, -9.1395, 50, 1, Search: "dragon"), CancellationToken.None)).Items;

        result.Should().OnlyContain(r => r.ArtistSlug == "near-artist");
    }

    [Fact]
    public async Task Search_composes_with_style_filter_as_AND()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "img1.jpg", Style = "japanese" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "img2.jpg", Style = "blackwork" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Style: "japanese", Search: "lima"), CancellationToken.None)).Items;

        result.Should().ContainSingle(r => r.ImageUrl == "img1.jpg");
    }

    [Fact]
    public async Task Blank_search_behaves_identically_to_no_search()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        await SeedArtist(studioId, "ana-lima", "a@x.com", ["img1.jpg"]);
        await SeedArtist(studioId, "rui-costa", "r@x.com", ["img2.jpg"]);

        List<PortfolioImageResponse> withoutSearch = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        List<PortfolioImageResponse> withBlankSearch = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Search: "   "), CancellationToken.None)).Items;

        withBlankSearch.Select(r => r.ArtistSlug).Should()
            .BeEquivalentTo(withoutSearch.Select(r => r.ArtistSlug));
    }

    [Fact]
    public async Task Category_filter_returns_only_matching_images()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "fresh.jpg", Category = "fresh" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "design.jpg", Category = "design" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Category: "fresh"), CancellationToken.None)).Items;

        result.Should().ContainSingle(r => r.ImageUrl == "fresh.jpg");
    }

    [Fact]
    public async Task Category_and_style_filters_compose_as_AND()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "match.jpg", Style = "japanese", Category = "healed" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "wrong-category.jpg", Style = "japanese", Category = "fresh" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "wrong-style.jpg", Style = "blackwork", Category = "healed" });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Style: "japanese", Category: "healed"), CancellationToken.None)).Items;

        result.Should().ContainSingle(r => r.ImageUrl == "match.jpg");
    }

    [Fact]
    public async Task No_category_filter_returns_all_categories_including_uncategorized()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink Palace", Slug = "ink-palace", City = "Lisbon", Latitude = 38.7169, Longitude = -9.1395, IsActive = true });

        Artist artist = await SeedArtist(studioId, "ana-lima", "a@x.com", []);
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "fresh.jpg", Category = "fresh" });
        _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studioId, ImageUrl = "uncategorized.jpg", Category = null });
        await _db.SaveChangesAsync();

        List<PortfolioImageResponse> result = (await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1), CancellationToken.None)).Items;

        result.Should().HaveCount(2);
    }

    // ── DISCOVER-FIXES D6: the total and the sort ─────────────────────────────────────────────────────────

    private static readonly DateTime Day = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private Guid SeedStudio(string slug, double lat = 41.33, double lng = 19.82, bool isActive = true)
    {
        Guid id = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = id, Name = slug, Slug = slug, City = "Tirana", Latitude = lat, Longitude = lng, IsActive = isActive });
        return id;
    }

    private async Task SeedImage(Artist artist, string url, DateTime createdAt, string? style = null, string? category = null)
    {
        _db.PortfolioImages.Add(new PortfolioImage
        {
            ArtistId = artist.Id,
            StudioId = artist.StudioId,
            ImageUrl = url,
            CreatedAt = createdAt,
            Style = style,
            Category = category,
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Total_counts_every_match_of_each_filter_not_the_page()
    {
        Artist near = await SeedArtist(SeedStudio("near"), "near-artist", "n@x.com", []);
        Artist far = await SeedArtist(SeedStudio("far", lat: 52.52, lng: 13.40), "far-artist", "f@x.com", []);
        await SeedImage(near, "1.jpg", Day, style: "japanese", category: "fresh");
        await SeedImage(near, "2.jpg", Day, style: "japanese", category: "healed");
        await SeedImage(near, "3.jpg", Day, style: "blackwork", category: "healed");
        await SeedImage(far, "4.jpg", Day, style: "japanese", category: "healed");

        async Task<int> Total(GetPortfolioFeedQuery query) => (await CreateSut().Handle(query, CancellationToken.None)).Total;

        (await Total(new GetPortfolioFeedQuery(null, null, 50, 1, 1))).Should().Be(4);
        (await Total(new GetPortfolioFeedQuery(null, null, 50, 1, 1, Style: "japanese"))).Should().Be(3);
        (await Total(new GetPortfolioFeedQuery(null, null, 50, 1, 1, Category: "fresh"))).Should().Be(1);
        (await Total(new GetPortfolioFeedQuery(null, null, 50, 1, 1, Search: "far-artist"))).Should().Be(1);
        (await Total(new GetPortfolioFeedQuery(41.33, 19.82, 50, 1, 1))).Should().Be(3);
        (await Total(new GetPortfolioFeedQuery(41.33, 19.82, 50, 1, 1, Style: "japanese", Category: "healed"))).Should().Be(1);
        (await Total(new GetPortfolioFeedQuery(null, null, 50, 1, 1, Style: "watercolor"))).Should().Be(0);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(GetPortfolioFeedQuery.SortNearest)]
    public async Task Every_page_has_the_same_total_also_past_the_end(string? sort)
    {
        Artist artist = await SeedArtist(SeedStudio("ink"), "ana-lima", "a@x.com", []);
        for (int i = 0; i < 5; i++) await SeedImage(artist, $"{i}.jpg", Day.AddHours(i));

        async Task<PortfolioFeedPage> Page(int page) => await CreateSut().Handle(
            new GetPortfolioFeedQuery(41.33, 19.82, 50, page, 2, Sort: sort), CancellationToken.None);

        PortfolioFeedPage[] pages = [await Page(1), await Page(2), await Page(3), await Page(4)];

        pages.Select(p => p.Total).Should().Equal(5, 5, 5, 5);
        pages.Select(p => p.Items.Count).Should().Equal(2, 2, 1, 0);
        pages.SelectMany(p => p.Items).Select(i => i.ImageUrl).Should().Equal("4.jpg", "3.jpg", "2.jpg", "1.jpg", "0.jpg");
    }

    [Theory]
    [InlineData(null)]
    [InlineData(GetPortfolioFeedQuery.SortNearest)]
    public async Task An_inactive_studios_images_are_not_counted_and_never_shorten_a_page(string? sort)
    {
        Artist active = await SeedArtist(SeedStudio("active"), "joao-silva", "j@x.com", []);
        Artist inactive = await SeedArtist(SeedStudio("inactive", isActive: false), "pedro-lopes", "p@x.com", []);
        for (int i = 0; i < 3; i++) await SeedImage(active, $"shown-{i}.jpg", Day.AddHours(i));
        // Newer than every shown one, so filtering after paging would take the whole first page.
        for (int i = 0; i < 3; i++) await SeedImage(inactive, $"hidden-{i}.jpg", Day.AddDays(1));

        // No location with the default sort: with one, the radius filter alone would already leave the studio out.
        (double? lat, double? lng) = sort is null ? ((double?)null, (double?)null) : (41.33, 19.82);
        PortfolioFeedPage page = await CreateSut().Handle(
            new GetPortfolioFeedQuery(lat, lng, 50, 1, 3, Sort: sort), CancellationToken.None);

        page.Items.Select(i => i.ImageUrl).Should().Equal("shown-2.jpg", "shown-1.jpg", "shown-0.jpg");
        page.Total.Should().Be(3);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(GetPortfolioFeedQuery.SortNewest)]
    public async Task Newest_is_strictly_by_upload_whatever_the_ratings(string? sort)
    {
        Artist rated = await SeedArtist(SeedStudio("rated"), "rated", "r@x.com", []);
        Artist unrated = await SeedArtist(SeedStudio("unrated"), "unrated", "u@x.com", []);
        await SeedImage(rated, "oldest.jpg", Day);
        await SeedImage(unrated, "middle.jpg", Day.AddHours(1));
        await SeedImage(unrated, "newest.jpg", Day.AddHours(2));
        // Five stars for the oldest one: the score the feed used before put it first.
        Guid oldestId = _db.PortfolioImages.Single(p => p.ImageUrl == "oldest.jpg").Id;
        for (int i = 0; i < 5; i++)
            _db.Reviews.Add(Review.ForPortfolioImage(oldestId, Guid.NewGuid(), "A client", 5, "Great"));
        await _db.SaveChangesAsync();

        PortfolioFeedPage page = await CreateSut().Handle(
            new GetPortfolioFeedQuery(null, null, 50, 1, Sort: sort), CancellationToken.None);

        page.Items.Select(i => i.ImageUrl).Should().Equal("newest.jpg", "middle.jpg", "oldest.jpg");
        page.Items[2].ImageAverageRating.Should().Be(5m);
    }

    [Fact]
    public async Task Nearest_is_by_studio_distance_then_newest_across_pages()
    {
        // From Tirana: the studio there, then Durrës (about 33 km). The far one is the newest, so newest would differ.
        Artist durres = await SeedArtist(SeedStudio("durres", lat: 41.32, lng: 19.45), "durres", "d@x.com", []);
        Artist tirana = await SeedArtist(SeedStudio("tirana"), "tirana", "t@x.com", []);
        await SeedImage(tirana, "tirana-old.jpg", Day);
        await SeedImage(tirana, "tirana-new.jpg", Day.AddHours(1));
        await SeedImage(durres, "durres-old.jpg", Day.AddHours(2));
        await SeedImage(durres, "durres-new.jpg", Day.AddHours(3));

        async Task<List<PortfolioImageResponse>> Page(int page) => (await CreateSut().Handle(
            new GetPortfolioFeedQuery(41.33, 19.82, 50, page, 3, Sort: GetPortfolioFeedQuery.SortNearest), CancellationToken.None)).Items;

        (await Page(1)).Select(i => i.ImageUrl).Should().Equal("tirana-new.jpg", "tirana-old.jpg", "durres-new.jpg");
        List<PortfolioImageResponse> second = await Page(2);
        second.Select(i => i.ImageUrl).Should().Equal("durres-old.jpg");
        second[0].DistanceKm.Should().BeInRange(25, 40);
    }
}
