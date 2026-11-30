using FluentAssertions;
using NSubstitute;
using NSubstitute.Core;
using Pena_e_Arte.Application.Artists.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Artists;

public class ResendArtistInviteHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IJobScheduler _scheduler = Substitute.For<IJobScheduler>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly Guid _studioId = Guid.NewGuid();

    private ResendArtistInviteHandler CreateSut() => new(_db, _scheduler, _identity);

    private async Task<Artist> SeedArtist(string email, string firstName = "Rui")
    {
        Artist artist = new() { StudioId = _studioId, FirstName = firstName, LastName = "Tavares", Email = email };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        return artist;
    }

    [Fact]
    public async Task Handle_ExistingArtist_EnqueuesInviteByArtistId()
    {
        Artist artist = await SeedArtist("rui@studio.com");

        await CreateSut().Handle(new ResendArtistInviteCommand(artist.Id), default);

        _scheduler.Received(1).EnqueueArtistInvite(artist.Id);
    }

    [Fact]
    public async Task Handle_EmojiInFirstName_PassesNoTypedTextToTheScheduler()
    {
        // The hangfire_ tables are 3-byte utf8: a name like this one cannot be stored as a job argument.
        // Checked on the recorded call, not the signature, so a string parameter added back later fails here.
        Artist artist = await SeedArtist("ana@studio.com", firstName: "Ana 🌸");

        await CreateSut().Handle(new ResendArtistInviteCommand(artist.Id), default);

        ICall call = _scheduler.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IJobScheduler.EnqueueArtistInvite));
        call.GetArguments().Should().NotContain(a => a is string, "only ids and flags may reach job storage");
        call.GetArguments()[0].Should().Be(artist.Id);
    }

    [Fact]
    public async Task Handle_ArtistNotFound_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(new ResendArtistInviteCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_ArtistNotFound_DoesNotEnqueueInvite()
    {
        try { await CreateSut().Handle(new ResendArtistInviteCommand(Guid.NewGuid()), default); } catch { }

        _scheduler.DidNotReceiveWithAnyArgs().EnqueueArtistInvite(default);
    }

    [Fact]
    public async Task Handle_ArtistIsOwnersOwnLinkedProfile_ThrowsBusinessRuleViolationException()
    {
        Guid ownerUserId = Guid.NewGuid();
        Artist artist = new()
        {
            StudioId = _studioId,
            UserId = ownerUserId,
            FirstName = "Rui",
            LastName = "Tavares",
            Email = "owner@studio.com",
        };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        _identity.GetUserRolesAsync(ownerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "owner" });

        Func<Task> act = () => CreateSut().Handle(new ResendArtistInviteCommand(artist.Id), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ArtistIsOwnersOwnLinkedProfile_DoesNotEnqueueInvite()
    {
        Guid ownerUserId = Guid.NewGuid();
        Artist artist = new()
        {
            StudioId = _studioId,
            UserId = ownerUserId,
            FirstName = "Rui",
            LastName = "Tavares",
            Email = "owner@studio.com",
        };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        _identity.GetUserRolesAsync(ownerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "owner" });

        try { await CreateSut().Handle(new ResendArtistInviteCommand(artist.Id), default); } catch { }

        _scheduler.DidNotReceiveWithAnyArgs().EnqueueArtistInvite(default);
    }

    [Fact]
    public async Task Handle_ArtistIsRegularArtistAccount_StillEnqueuesInvite()
    {
        Guid artistUserId = Guid.NewGuid();
        Artist artist = new()
        {
            StudioId = _studioId,
            UserId = artistUserId,
            FirstName = "Rui",
            LastName = "Tavares",
            Email = "artist@studio.com",
        };
        _db.Artists.Add(artist);
        await _db.SaveChangesAsync();
        _identity.GetUserRolesAsync(artistUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });

        await CreateSut().Handle(new ResendArtistInviteCommand(artist.Id), default);

        _scheduler.Received(1).EnqueueArtistInvite(artist.Id);
    }
}
