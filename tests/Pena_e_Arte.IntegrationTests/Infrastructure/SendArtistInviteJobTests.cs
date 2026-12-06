using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// The job runs with no tenant, like Hangfire runs it, against the real AppDbContext and its real Artist filter
/// (StudioId == tenant AND DeletedAt == null). That is the point: without IgnoreQueryFilters the read finds
/// nothing, and with it the soft-delete half has to come back as an explicit predicate (approved usage #58).
/// </summary>
[Collection("Database")]
public class SendArtistInviteJobTests(DatabaseFixture fixture)
{
    // A 4-byte character: the reason the job takes an id (the hangfire_ tables are 3-byte utf8).
    private const string EmojiFirstName = "Ana 🌸";

    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IEmailRenderer _renderer = Substitute.For<IEmailRenderer>();
    private readonly IAppSettings _settings = Substitute.For<IAppSettings>();

    private SendArtistInviteJob CreateSut(AppDbContext db)
    {
        _identity.GeneratePasswordResetTokenAsync(Arg.Any<string>()).Returns((true, "reset-token", (string?)null));
        _settings.BaseUrl.Returns("https://app.tattooos.co");
        _renderer.RenderArtistInvite(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>()).Returns("<html/>");
        return new(_identity, _notifications, _renderer, _settings, db, NullLogger<SendArtistInviteJob>.Instance);
    }

    private async Task<(Guid ArtistId, Guid StudioId, string Email)> SeedArtist(bool softDeleted = false)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);
        Guid studioId = Guid.NewGuid();
        Studio studio = new()
        {
            Id = studioId,
            Name = "Ink Studio",
            Slug = studioId.ToString("N")[..8],
            CountryCode = "AL",
            Currency = "ALL",
        };
        string email = $"{Guid.NewGuid():N}@artist.test";
        Artist artist = new() { StudioId = studioId, FirstName = EmojiFirstName, LastName = "Lima", Email = email };
        if (softDeleted) artist.DeletedAt = DateTime.UtcNow;
        ctx.Studios.Add(studio);
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();
        return (artist.Id, studioId, email);
    }

    [Fact]
    public async Task SendAsync_ArtistWithEmojiInName_NoTenant_ReadsTheRowAndSendsTheInvite()
    {
        (Guid artistId, _, string email) = await SeedArtist();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        await CreateSut(db).SendAsync(artistId, isRejoiningArtist: false);

        _renderer.Received(1).RenderArtistInvite(EmojiFirstName, "Ink Studio", Arg.Is<string>(u => u.Contains("token=reset-token")), false);
        await _notifications.Received(1).SendEmailAsync(email, "You've been invited to Ink Studio", "<html/>", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_RejoiningArtist_UsesTheRejoiningCopy()
    {
        (Guid artistId, _, string email) = await SeedArtist();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        await CreateSut(db).SendAsync(artistId, isRejoiningArtist: true);

        _renderer.Received(1).RenderArtistInvite(EmojiFirstName, "Ink Studio", Arg.Any<string>(), true);
        await _notifications.Received(1).SendEmailAsync(email, "You've been added to Ink Studio", "<html/>", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendAsync_SoftDeletedArtist_IsNotSentAnInvite()
    {
        // IgnoreQueryFilters drops the DeletedAt half of the Artist filter too: this pins the explicit predicate.
        (Guid artistId, _, _) = await SeedArtist(softDeleted: true);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).SendAsync(artistId);

        await act.Should().NotThrowAsync("a removed artist will never succeed on retry");
        await _identity.DidNotReceiveWithAnyArgs().GeneratePasswordResetTokenAsync(default!);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task SendAsync_MissingArtist_ReturnsWithoutThrowingOrSending()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).SendAsync(Guid.NewGuid());

        await act.Should().NotThrowAsync("a missing row will never succeed on retry");
        await _identity.DidNotReceiveWithAnyArgs().GeneratePasswordResetTokenAsync(default!);
        await _notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
    }

    [Fact]
    public async Task SendAsync_SendFailure_Propagates_SoHangfireRetries()
    {
        (Guid artistId, _, _) = await SeedArtist();
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("smtp down")));
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).SendAsync(artistId);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public void NoPublicSendAsync_TakesAString_SoNoAddressOrNameIsStoredInHangfire()
    {
        // TD8 (6 Dec 2026): the pre-30 Nov (email, firstName, studioId, rejoining) overload was removed once a
        // read-only production count found no stored job with that signature. Hangfire stores a job's arguments, so a
        // string parameter here would put an address or a name back into job storage (CLAUDE.md rule 3).
        IEnumerable<System.Reflection.MethodInfo> sends = typeof(SendArtistInviteJob).GetMethods()
            .Where(m => m.Name == nameof(SendArtistInviteJob.SendAsync));

        sends.Should().ContainSingle()
            .Which.GetParameters().Select(p => p.ParameterType).Should().NotContain(typeof(string));
    }
}
