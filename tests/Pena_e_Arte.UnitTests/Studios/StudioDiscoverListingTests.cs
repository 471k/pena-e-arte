using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Public;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using StackExchange.Redis;

namespace Pena_e_Arte.UnitTests.Studios;

/// <summary>
/// "Listed on Discover" (7 Dec 2026): the owner's switch takes a studio and its artists out of every place where
/// people browse (Discover's Studios tab and portfolio feed, the Studio Map, the sitemap) and marks their pages
/// "noindex", while the pages themselves keep answering by direct link.
/// </summary>
public class StudioDiscoverListingTests
{
    private const double Lat = 41.3275;
    private const double Lng = 19.8187;

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();

    private async Task<Studio> SeedStudioAsync(string slug, bool listed)
    {
        Studio studio = new()
        {
            Name = slug,
            Slug = slug,
            City = "Tirana",
            CountryCode = "AL",
            Currency = "ALL",
            Latitude = Lat,
            Longitude = Lng,
            IsActive = true,
            IsPublished = true,
            ListedOnDiscover = listed,
        };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();
        return studio;
    }

    private async Task<Artist> SeedArtistAsync(Studio studio, string slug, int images = 2)
    {
        Artist artist = new()
        {
            StudioId = studio.Id,
            FirstName = slug,
            LastName = "Test",
            Email = $"{Guid.NewGuid():N}@test.com",
            IsActive = true,
        };
        artist.SetSlug(slug);
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();

        _db.ArtistSchedules.Add(new ArtistSchedule
        {
            ArtistId = artist.Id,
            StudioId = studio.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartTime = TimeSpan.FromHours(9),
            EndTime = TimeSpan.FromHours(18),
            IsAvailable = true,
        });
        for (int i = 0; i < images; i++)
            _db.PortfolioImages.Add(new PortfolioImage { ArtistId = artist.Id, StudioId = studio.Id, ImageUrl = $"{slug}-{i}.jpg" });
        await _db.SaveChangesAsync();
        return artist;
    }

    private GetPortfolioFeedHandler CreateFeed()
    {
        RedisValue[] redisValues = Enumerable.Repeat((RedisValue)10L, 100).ToArray();
        IDatabase redisDb = Substitute.For<IDatabase>();
        redisDb.StringGetAsync(Arg.Any<RedisKey[]>(), Arg.Any<CommandFlags>())
               .Returns(_ => Task.FromResult(redisValues));
        IConnectionMultiplexer redis = Substitute.For<IConnectionMultiplexer>();
        redis.GetDatabase(Arg.Any<int>(), Arg.Any<object?>()).Returns(redisDb);
        return new GetPortfolioFeedHandler(_db, redis);
    }

    // ── The owner's switch ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_new_studio_is_listed_by_default() =>
        new Studio().ListedOnDiscover.Should().BeTrue();

    [Fact]
    public async Task Owner_takes_the_studio_off_Discover_and_puts_it_back()
    {
        Studio studio = await SeedStudioAsync("ink", listed: true);
        _tenant.StudioId.Returns(studio.Id);
        UpdateStudioDiscoverListingHandler sut = new(_db, _tenant);

        StudioResponse off = await sut.Handle(new UpdateStudioDiscoverListingCommand(studio.Id, false), default);
        off.ListedOnDiscover.Should().BeFalse();
        _db.Studios.Single().ListedOnDiscover.Should().BeFalse();
        // Nothing else about the studio moves: it is still active and its page is still published.
        off.IsActive.Should().BeTrue();
        off.IsPublished.Should().BeTrue();

        StudioResponse on = await sut.Handle(new UpdateStudioDiscoverListingCommand(studio.Id, true), default);
        on.ListedOnDiscover.Should().BeTrue();
        _db.Studios.Single().ListedOnDiscover.Should().BeTrue();
    }

    [Fact]
    public async Task Another_studios_id_is_not_found()
    {
        Studio mine = await SeedStudioAsync("mine", listed: true);
        Studio theirs = await SeedStudioAsync("theirs", listed: true);
        _tenant.StudioId.Returns(mine.Id);

        Func<Task> act = () => new UpdateStudioDiscoverListingHandler(_db, _tenant)
            .Handle(new UpdateStudioDiscoverListingCommand(theirs.Id, false), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.Studios.Single(s => s.Id == theirs.Id).ListedOnDiscover.Should().BeTrue();
    }

    [Fact]
    public void The_change_is_audited_against_the_studio()
    {
        Guid studioId = Guid.NewGuid();
        IAuditableCommand command = new UpdateStudioDiscoverListingCommand(studioId, false);

        command.AuditAction.Should().Be(AuditActions.StudioDiscoverListingChanged);
        command.AuditTargetType.Should().Be(AuditTargetTypes.Studio);
        command.AuditTargetId.Should().Be(studioId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Validator_accepts_either_answer(bool listed) =>
        new UpdateStudioDiscoverListingValidator().ShouldBeValid(new UpdateStudioDiscoverListingCommand(Guid.NewGuid(), listed));

    [Fact]
    public void Validator_refuses_a_missing_answer_instead_of_reading_it_as_unlisted() =>
        new UpdateStudioDiscoverListingValidator()
            .ShouldFailOn(new UpdateStudioDiscoverListingCommand(Guid.NewGuid(), null), "ListedOnDiscover");

    [Fact]
    public void Validator_refuses_an_empty_studio_id() =>
        new UpdateStudioDiscoverListingValidator()
            .ShouldFailOn(new UpdateStudioDiscoverListingCommand(Guid.Empty, true), "StudioId");

    // ── Every place where people browse ───────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Discover_studios_tab_leaves_an_unlisted_studio_out()
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        await SeedArtistAsync(listed, "ana");
        await SeedArtistAsync(await SeedStudioAsync("unlisted", listed: false), "hidden");

        List<NearbyStudioResponse> result = await new GetNearbyStudiosHandler(_db)
            .Handle(new GetNearbyStudiosQuery(Lat, Lng, 50), default);

        result.Select(s => s.StudioId).Should().Equal(listed.Id);
    }

    [Fact]
    public async Task Studio_map_leaves_an_unlisted_studio_out()
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        await SeedArtistAsync(listed, "ana");
        await SeedArtistAsync(await SeedStudioAsync("unlisted", listed: false), "hidden");

        List<StudioMapItemResponse> result = await new GetStudioMapHandler(_db).Handle(new GetStudioMapQuery(), default);

        result.Select(s => s.Id).Should().Equal(listed.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Portfolio_feed_leaves_an_unlisted_studios_images_out(bool withLocation)
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        Studio unlisted = await SeedStudioAsync("unlisted", listed: false);
        await SeedArtistAsync(listed, "ana");
        await SeedArtistAsync(unlisted, "hidden");

        GetPortfolioFeedQuery query = withLocation
            ? new GetPortfolioFeedQuery(Lat, Lng, 50, 1)
            : new GetPortfolioFeedQuery(null, null, 50, 1);
        List<PortfolioImageResponse> result = (await CreateFeed().Handle(query, default)).Items;

        result.Should().HaveCount(2);
        result.Select(r => r.ArtistSlug).Distinct().Should().Equal("ana");
    }

    [Fact]
    public async Task Portfolio_feed_page_is_not_short_because_of_unlisted_images()
    {
        // The unlisted studio's images are filtered in the query, before paging: with a page size of 3 and
        // three listed images, the first page is full whatever the unlisted studio holds.
        Studio listed = await SeedStudioAsync("listed", listed: true);
        Studio unlisted = await SeedStudioAsync("unlisted", listed: false);
        await SeedArtistAsync(unlisted, "hidden", images: 6);
        await SeedArtistAsync(listed, "ana", images: 3);

        List<PortfolioImageResponse> result = (await CreateFeed()
            .Handle(new GetPortfolioFeedQuery(null, null, 50, 1, 3), default)).Items;

        result.Should().HaveCount(3);
        result.Should().OnlyContain(r => r.ArtistSlug == "ana");
    }

    [Fact]
    public async Task Sitemap_leaves_an_unlisted_studio_and_its_artists_out()
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        Studio unlisted = await SeedStudioAsync("unlisted", listed: false);
        await SeedArtistAsync(listed, "ana");
        await SeedArtistAsync(unlisted, "hidden");

        List<string> paths = (await new GetSitemapUrlsHandler(_db).Handle(new GetSitemapUrlsQuery(), default))
            .Select(u => u.Path).ToList();

        paths.Should().Contain(["/s/listed", "/artist/ana"]);
        paths.Should().NotContain(["/s/unlisted", "/artist/hidden"]);
    }

    // ── The pages still answer by direct link, and say "noindex" ──────────────────────────────────────────

    [Fact]
    public async Task Unlisted_studio_page_still_answers_and_carries_the_flag()
    {
        await SeedArtistAsync(await SeedStudioAsync("unlisted", listed: false), "hidden");

        PublicStudioResponse? page = await new GetPublicStudioHandler(_db, TimeProvider.System).Handle(new GetPublicStudioQuery("unlisted"), default);

        page.Should().NotBeNull();
        page!.ListedOnDiscover.Should().BeFalse();
        page.ShowBookingCta.Should().BeTrue();
    }

    [Fact]
    public async Task Unlisted_studios_artist_page_still_answers_and_carries_the_flag()
    {
        Studio unlisted = await SeedStudioAsync("unlisted", listed: false);
        await SeedArtistAsync(unlisted, "hidden");

        PublicArtistResponse? page = await new GetPublicArtistHandler(_db).Handle(new GetPublicArtistQuery("hidden", null), default);

        page.Should().NotBeNull();
        page!.ListedOnDiscover.Should().BeFalse();
        page.ShowBookingCta.Should().BeTrue();
    }

    [Fact]
    public async Task Listed_pages_carry_the_flag_as_true()
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        await SeedArtistAsync(listed, "ana");

        (await new GetPublicStudioHandler(_db, TimeProvider.System).Handle(new GetPublicStudioQuery("listed"), default))!
            .ListedOnDiscover.Should().BeTrue();
        (await new GetPublicArtistHandler(_db).Handle(new GetPublicArtistQuery("ana", null), default))!
            .ListedOnDiscover.Should().BeTrue();
    }

    [Fact]
    public async Task Crawler_shells_say_noindex_for_an_unlisted_studio_and_its_artist()
    {
        Studio unlisted = await SeedStudioAsync("unlisted", listed: false);
        await SeedArtistAsync(unlisted, "hidden");
        PublicStudioResponse studioPage = (await new GetPublicStudioHandler(_db, TimeProvider.System).Handle(new GetPublicStudioQuery("unlisted"), default))!;
        PublicArtistResponse artistPage = (await new GetPublicArtistHandler(_db).Handle(new GetPublicArtistQuery("hidden", null), default))!;

        string studioHtml = SeoShellHtmlWriter.BuildStudioShell(studioPage, "https://tattooos.co");
        string artistHtml = SeoShellHtmlWriter.BuildArtistShell(artistPage, "https://tattooos.co");

        foreach (string html in new[] { studioHtml, artistHtml })
        {
            html.Should().Contain("name=\"robots\" content=\"noindex\"");
            html.Should().NotContain("index,follow");
        }
    }

    [Fact]
    public async Task Crawler_shells_say_index_follow_for_a_listed_studio_and_its_artist()
    {
        Studio listed = await SeedStudioAsync("listed", listed: true);
        await SeedArtistAsync(listed, "ana");
        PublicStudioResponse studioPage = (await new GetPublicStudioHandler(_db, TimeProvider.System).Handle(new GetPublicStudioQuery("listed"), default))!;
        PublicArtistResponse artistPage = (await new GetPublicArtistHandler(_db).Handle(new GetPublicArtistQuery("ana", null), default))!;

        SeoShellHtmlWriter.BuildStudioShell(studioPage, "https://tattooos.co")
            .Should().Contain("name=\"robots\" content=\"index,follow\"").And.NotContain("noindex");
        SeoShellHtmlWriter.BuildArtistShell(artistPage, "https://tattooos.co")
            .Should().Contain("name=\"robots\" content=\"index,follow\"").And.NotContain("noindex");
    }
}
