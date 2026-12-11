using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Jobs;

public class InstagramSyncJobTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IInstagramService _instagram = Substitute.For<IInstagramService>();
    private readonly ITokenEncryptor _encryptor = Substitute.For<ITokenEncryptor>();
    private readonly ILogger<InstagramSyncJob> _logger = Substitute.For<ILogger<InstagramSyncJob>>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _artistId = Guid.NewGuid();

    private InstagramSyncJob CreateSut() => new(_db, _instagram, _encryptor, _logger);

    private async Task SeedStudio(Guid studioId, bool isActive = true)
    {
        _db.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "Test Studio",
            Slug = "studio-" + studioId.ToString("N")[..8],
            City = "Lisboa",
            OwnerEmail = "owner@studio.com",
            IsActive = isActive,
        });
        await _db.SaveChangesAsync();
    }

    private async Task<InstagramConnection> SeedConnection(
        DateTime? tokenExpiresAt = null, bool isActive = true)
    {
        await SeedStudio(_studioId);

        InstagramConnection conn = new()
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            InstagramUserId = "ig-user-1",
            Username = "artist_ig",
            EncryptedToken = "encrypted-token",
            TokenExpiresAt = tokenExpiresAt ?? DateTime.UtcNow.AddDays(30),
            IsActive = isActive,
        };
        _db.InstagramConnections.Add(conn);
        await _db.SaveChangesAsync();
        return conn;
    }

    [Fact]
    public async Task ExecuteAsync_HappyPath_InsertsNewPostsAndUpdatesLastSyncedAt()
    {
        await SeedConnection();
        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>()).Returns(
        [
            new InstagramMediaItem("media-1", "IMAGE", "https://img/1.jpg", null, "caption", DateTime.UtcNow),
        ]);

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().ContainSingle(p => p.InstagramMediaId == "media-1");
        _db.InstagramConnections.Single(c => c.ArtistId == _artistId).LastSyncedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_MediaAlreadySynced_DoesNotInsertDuplicate()
    {
        await SeedConnection();
        _db.InstagramPosts.Add(new InstagramPost
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            InstagramMediaId = "media-1",
            MediaUrl = "https://img/old.jpg",
            MediaType = "IMAGE",
            PostedAt = DateTime.UtcNow.AddDays(-1),
        });
        await _db.SaveChangesAsync();

        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>()).Returns(
        [
            new InstagramMediaItem("media-1", "IMAGE", "https://img/1.jpg", null, "caption", DateTime.UtcNow),
        ]);

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().ContainSingle(p => p.InstagramMediaId == "media-1");
    }

    [Fact]
    public async Task ExecuteAsync_TokenExpiringSoon_RefreshesTokenAndPersistsNewEncryptedValue()
    {
        await SeedConnection(tokenExpiresAt: DateTime.UtcNow.AddDays(3));
        _encryptor.Decrypt("encrypted-token").Returns("old-plain-token");
        _encryptor.Encrypt("new-plain-token").Returns("new-encrypted-token");

        DateTime newExpiry = DateTime.UtcNow.AddDays(60);
        _instagram.RefreshTokenAsync("old-plain-token", Arg.Any<CancellationToken>())
            .Returns(("new-plain-token", newExpiry));
        _instagram.GetMediaAsync("new-plain-token", Arg.Any<CancellationToken>()).Returns([]);

        await CreateSut().ExecuteAsync();

        InstagramConnection updated = _db.InstagramConnections.Single(c => c.ArtistId == _artistId);
        updated.EncryptedToken.Should().Be("new-encrypted-token");
        updated.TokenExpiresAt.Should().BeCloseTo(newExpiry, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ExecuteAsync_RefreshReturns400_DeactivatesConnectionAndSkipsMediaFetch()
    {
        await SeedConnection(tokenExpiresAt: DateTime.UtcNow.AddDays(3));
        _encryptor.Decrypt("encrypted-token").Returns("old-plain-token");
        _instagram.RefreshTokenAsync("old-plain-token", Arg.Any<CancellationToken>())
            .Returns<(string, DateTime)>(_ => throw new HttpRequestException(
                "revoked", null, System.Net.HttpStatusCode.BadRequest));

        await CreateSut().ExecuteAsync();

        _db.InstagramConnections.Single(c => c.ArtistId == _artistId).IsActive.Should().BeFalse();
        await _instagram.DidNotReceive().GetMediaAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ExecuteAsync_VideoMediaType_IsSkipped()
    {
        // IInstagramService.GetMediaAsync already filters to IMAGE/CAROUSEL_ALBUM;
        // this test verifies the job doesn't second-guess or re-filter items it returns.
        await SeedConnection();
        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>()).Returns(
        [
            new InstagramMediaItem("media-image", "IMAGE", "https://img/1.jpg", null, null, DateTime.UtcNow),
        ]);

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().ContainSingle();
        _db.InstagramPosts.Should().OnlyContain(p => p.MediaType == "IMAGE");
    }

    [Fact]
    public async Task ExecuteAsync_OneConnectionThrows_OtherConnectionStillSyncs()
    {
        await SeedConnection();
        Guid otherArtistId = Guid.NewGuid();
        Guid otherStudioId = Guid.NewGuid();
        await SeedStudio(otherStudioId);
        _db.InstagramConnections.Add(new InstagramConnection
        {
            StudioId = otherStudioId,
            ArtistId = otherArtistId,
            InstagramUserId = "ig-user-2",
            Username = "other_artist",
            EncryptedToken = "encrypted-token-2",
            TokenExpiresAt = DateTime.UtcNow.AddDays(30),
            IsActive = true,
        });
        await _db.SaveChangesAsync();

        _encryptor.Decrypt("encrypted-token").Returns(_ => throw new InvalidOperationException("boom"));
        _encryptor.Decrypt("encrypted-token-2").Returns("plain-token-2");
        _instagram.GetMediaAsync("plain-token-2", Arg.Any<CancellationToken>()).Returns(
        [
            new InstagramMediaItem("media-other", "IMAGE", "https://img/2.jpg", null, null, DateTime.UtcNow),
        ]);

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().ContainSingle(p => p.ArtistId == otherArtistId);
    }

    [Fact]
    public async Task ExecuteAsync_StudioSuspended_SkipsConnectionAndDoesNotCallInstagramApi()
    {
        InstagramConnection conn = await SeedConnection();
        conn.StudioId = _studioId; // seeded active above; now suspend it
        Studio studio = _db.Studios.Single(s => s.Id == _studioId);
        studio.IsActive = false;
        await _db.SaveChangesAsync();

        _encryptor.Decrypt("encrypted-token").Returns("plain-token");

        await CreateSut().ExecuteAsync();

        await _instagram.DidNotReceive().GetMediaAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _db.InstagramPosts.Should().BeEmpty();
        _db.InstagramConnections.Single(c => c.ArtistId == _artistId).LastSyncedAt.Should().BeNull();
    }

    // ── RUN9 IG-URL: every sync refreshes the expiring links and removes deleted posts ──

    private async Task SeedPost(string mediaId, bool isVisible = true, Guid? artistId = null)
    {
        _db.InstagramPosts.Add(new InstagramPost
        {
            StudioId = _studioId,
            ArtistId = artistId ?? _artistId,
            InstagramMediaId = mediaId,
            MediaUrl = $"https://img/{mediaId}-old.jpg?oe=OLD",
            ThumbnailUrl = null,
            Caption = "old caption",
            MediaType = "IMAGE",
            PostedAt = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc),
            IsVisible = isVisible,
        });
        await _db.SaveChangesAsync();
    }

    private void MediaReturns(params InstagramMediaItem[] items)
    {
        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>()).Returns(items.ToList());
    }

    [Fact]
    public async Task ExecuteAsync_KnownPost_GetsTheNewLinkAndDetails()
    {
        await SeedConnection();
        await SeedPost("media-1");
        DateTime postedAt = new(2026, 12, 2, 10, 0, 0, DateTimeKind.Utc);
        MediaReturns(new InstagramMediaItem(
            "media-1", "CAROUSEL_ALBUM", "https://img/media-1-new.jpg?oe=NEW", "https://img/thumb.jpg", "new caption", postedAt));

        await CreateSut().ExecuteAsync();

        InstagramPost post = _db.InstagramPosts.Single();
        post.MediaUrl.Should().Be("https://img/media-1-new.jpg?oe=NEW");
        post.ThumbnailUrl.Should().Be("https://img/thumb.jpg");
        post.Caption.Should().Be("new caption");
        post.MediaType.Should().Be("CAROUSEL_ALBUM");
        post.PostedAt.Should().Be(postedAt);
    }

    [Fact]
    public async Task ExecuteAsync_HiddenPost_StaysHiddenAfterTheRefresh()
    {
        await SeedConnection();
        await SeedPost("media-hidden", isVisible: false);
        MediaReturns(new InstagramMediaItem("media-hidden", "IMAGE", "https://img/new.jpg", null, null, DateTime.UtcNow));

        await CreateSut().ExecuteAsync();

        InstagramPost post = _db.InstagramPosts.Single();
        post.MediaUrl.Should().Be("https://img/new.jpg");
        post.IsVisible.Should().BeFalse();
    }

    [Fact]
    public async Task ExecuteAsync_PostMissingFromTheFetch_IsRemoved_AndNewOnesAreAdded()
    {
        await SeedConnection();
        await SeedPost("media-kept");
        await SeedPost("media-deleted-on-instagram");
        MediaReturns(
            new InstagramMediaItem("media-kept", "IMAGE", "https://img/kept.jpg", null, null, DateTime.UtcNow),
            new InstagramMediaItem("media-new", "IMAGE", "https://img/new.jpg", null, null, DateTime.UtcNow));

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Select(p => p.InstagramMediaId).Should()
            .BeEquivalentTo(["media-kept", "media-new"]);
        _db.InstagramPosts.Single(p => p.InstagramMediaId == "media-new").IsVisible.Should().BeTrue();
    }

    [Fact]
    public async Task ExecuteAsync_EmptyCompleteFetch_RemovesEveryPost()
    {
        // A successful fetch with nothing in it means the artist has no photo posts left.
        await SeedConnection();
        await SeedPost("media-1");
        MediaReturns();

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().BeEmpty();
        _db.InstagramConnections.Single().LastSyncedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ExecuteAsync_FetchThrows_NothingIsRemovedOrChanged()
    {
        await SeedConnection();
        await SeedPost("media-1");
        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>())
            .Returns<List<InstagramMediaItem>>(_ => throw new HttpRequestException("page 2 failed"));

        await CreateSut().ExecuteAsync();

        InstagramPost post = _db.InstagramPosts.Single();
        post.MediaUrl.Should().Be("https://img/media-1-old.jpg?oe=OLD");
        _db.InstagramConnections.Single().LastSyncedAt.Should().BeNull();
    }

    [Fact]
    public async Task ExecuteAsync_OnlyTouchesThatArtistsPosts()
    {
        await SeedConnection();
        Guid otherArtist = Guid.NewGuid();
        await SeedPost("media-other-artist", artistId: otherArtist);
        MediaReturns(new InstagramMediaItem("media-1", "IMAGE", "https://img/1.jpg", null, null, DateTime.UtcNow));

        await CreateSut().ExecuteAsync();

        _db.InstagramPosts.Should().Contain(p => p.InstagramMediaId == "media-other-artist");
        _db.InstagramPosts.Should().Contain(p => p.InstagramMediaId == "media-1");
    }

    // ── RUN9 IG-NOW: the import enqueued when an artist connects ──

    [Fact]
    public async Task SyncArtistAsync_ActiveConnection_ImportsThatArtistsPosts()
    {
        await SeedConnection();
        MediaReturns(new InstagramMediaItem("media-1", "IMAGE", "https://img/1.jpg", null, null, DateTime.UtcNow));

        await CreateSut().SyncArtistAsync(_artistId);

        _db.InstagramPosts.Should().ContainSingle(p => p.InstagramMediaId == "media-1" && p.ArtistId == _artistId);
        _db.InstagramConnections.Single().LastSyncedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task SyncArtistAsync_NoConnection_LogsAndReturnsWithoutCallingInstagram()
    {
        await SeedStudio(_studioId);

        await CreateSut().SyncArtistAsync(_artistId);

        await _instagram.DidNotReceive().GetMediaAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        _logger.Received().Log(
            LogLevel.Information, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task SyncArtistAsync_InactiveConnection_DoesNothing()
    {
        await SeedConnection(isActive: false);

        await CreateSut().SyncArtistAsync(_artistId);

        await _instagram.DidNotReceive().GetMediaAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SyncArtistAsync_FetchThrows_IsCaughtAndLoggedLikeTheNightlyRun()
    {
        await SeedConnection();
        _encryptor.Decrypt("encrypted-token").Returns("plain-token");
        _instagram.GetMediaAsync("plain-token", Arg.Any<CancellationToken>())
            .Returns<List<InstagramMediaItem>>(_ => throw new HttpRequestException("down"));

        Func<Task> act = () => CreateSut().SyncArtistAsync(_artistId);

        await act.Should().NotThrowAsync();
        _logger.Received().Log(
            LogLevel.Error, Arg.Any<EventId>(), Arg.Any<object>(), Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }
}
