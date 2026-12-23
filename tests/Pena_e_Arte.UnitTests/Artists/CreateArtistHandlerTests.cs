using FluentAssertions;
using NSubstitute;
using NSubstitute.Core;
using Pena_e_Arte.Application.Artists.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Artists;

public class CreateArtistHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IJobScheduler _scheduler = Substitute.For<IJobScheduler>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CreateArtistHandlerTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _identity.CreateUserAsync(default!, default!, default!, default, default)
            .ReturnsForAnyArgs((true, Guid.NewGuid(), Array.Empty<string>()));
    }

    private CreateArtistHandler CreateSut() => new(_db, _tenant, _identity, _scheduler, _planLimits);

    [Fact]
    public void CreateArtistCommand_IsQuotaCheckedForArtists()
    {
        IQuotaCheckedCommand command = new CreateArtistCommand(new CreateArtistRequest("A", "B", "a@b.com", null));

        command.QuotaType.Should().Be(Pena_e_Arte.Domain.Enums.QuotaType.Artists);
    }

    [Fact]
    public async Task Handle_NewEmail_ReturnsArtistResponse()
    {
        CreateArtistRequest req = new("Rui", "Tavares", "rui@studio.com", [TattooStyle.NeoTraditional, TattooStyle.Realism]);

        ArtistResponse result = await CreateSut().Handle(new CreateArtistCommand(req), default);

        result.FirstName.Should().Be("Rui");
        result.LastName.Should().Be("Tavares");
        result.Email.Should().Be("rui@studio.com");
        result.Specializations.Should().BeEquivalentTo([TattooStyle.NeoTraditional, TattooStyle.Realism]);
        result.StudioId.Should().Be(_studioId);
        result.Id.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Handle_NewEmail_PersistsArtistToDb()
    {
        CreateArtistRequest req = new("Rui", "Tavares", "rui@studio.com", null);

        await CreateSut().Handle(new CreateArtistCommand(req), default);

        _db.Artists.Should().ContainSingle(a => a.Email == "rui@studio.com");
    }

    [Fact]
    public async Task Handle_NewArtist_StartsWithTheStudiosOpenDays()
    {
        await StartingSchedule.SeedHoursAsync(_db, _studioId, Guid.NewGuid());

        await CreateSut().Handle(new CreateArtistCommand(new("Rui", "Tavares", "rui@studio.com", null)), default);

        StartingSchedule.ShouldBeTheOpenDay(_db, _studioId);
    }

    [Fact]
    public async Task Handle_NullSpecializations_ReturnsArtistWithEmptySpecializations()
    {
        CreateArtistRequest req = new("Ana", "Lima", "ana@studio.com", null);

        ArtistResponse result = await CreateSut().Handle(new CreateArtistCommand(req), default);

        result.Specializations.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_DuplicateEmail_ThrowsBusinessRuleViolationException()
    {
        const string email = "duplicate@studio.com";
        _db.Artists.Add(new Artist
        {
            StudioId = _studioId,
            FirstName = "Existing",
            LastName = "Artist",
            Email = email
        });
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut()
            .Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage($"*{email}*");
    }

    [Fact]
    public async Task Handle_DuplicateEmail_DoesNotPersistSecondArtist()
    {
        const string email = "duplicate@studio.com";
        _db.Artists.Add(new Artist { StudioId = _studioId, FirstName = "A", LastName = "B", Email = email });
        await _db.SaveChangesAsync();

        try { await CreateSut().Handle(new CreateArtistCommand(new("C", "D", email, null)), default); } catch { }

        _db.Artists.Should().ContainSingle(a => a.Email == email);
    }

    [Fact]
    public async Task Handle_NewEmail_InvalidatesArtistsUsageCache()
    {
        CreateArtistRequest req = new("Rui", "Tavares", "rui@studio.com", null);

        await CreateSut().Handle(new CreateArtistCommand(req), default);

        await _planLimits.Received(1)
            .InvalidateUsageCacheAsync(Pena_e_Arte.Domain.Enums.QuotaType.Artists, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DuplicateEmail_DoesNotInvalidateUsageCache()
    {
        const string email = "duplicate@studio.com";
        _db.Artists.Add(new Artist { StudioId = _studioId, FirstName = "A", LastName = "B", Email = email });
        await _db.SaveChangesAsync();

        try { await CreateSut().Handle(new CreateArtistCommand(new("C", "D", email, null)), default); } catch { }

        await _planLimits.DidNotReceiveWithAnyArgs().InvalidateUsageCacheAsync(default, default);
    }

    // ── Cross-tenant account reuse guard (2026-08-21) ──────────────────────────────

    [Fact]
    public async Task Handle_EmailBelongsToExistingOwnerAccount_ThrowsBusinessRuleViolationException()
    {
        const string email = "owner-of-another-studio@example.com";
        Guid existingOwnerUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(existingOwnerUserId);
        _identity.GetUserRolesAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "owner" });
        _identity.GetTenantIdsAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { Guid.NewGuid() }); // owner's OWN studio — never this one

        Func<Task> act = () => CreateSut()
            .Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage($"*{email}*");
    }

    [Fact]
    public async Task Handle_EmailBelongsToExistingOwnerAccount_DoesNotPersistArtist()
    {
        const string email = "owner-of-another-studio@example.com";
        Guid existingOwnerUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(existingOwnerUserId);
        _identity.GetUserRolesAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "owner" });
        _identity.GetTenantIdsAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { Guid.NewGuid() });

        try { await CreateSut().Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default); } catch { }

        _db.Artists.Should().NotContain(a => a.Email == email);
    }

    [Fact]
    public async Task Handle_EmailBelongsToExistingOwnerAccount_DoesNotEnqueueInviteEmail()
    {
        const string email = "owner-of-another-studio@example.com";
        Guid existingOwnerUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(existingOwnerUserId);
        _identity.GetUserRolesAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "owner" });
        _identity.GetTenantIdsAsync(existingOwnerUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { Guid.NewGuid() });

        try { await CreateSut().Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default); } catch { }

        _scheduler.DidNotReceiveWithAnyArgs().EnqueueArtistInvite(default);
    }

    [Fact]
    public async Task Handle_EmailBelongsToArtistAtDifferentStudio_ThrowsBusinessRuleViolationException()
    {
        const string email = "artist-at-another-studio@example.com";
        Guid existingArtistUserId = Guid.NewGuid();
        Guid otherStudioId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(existingArtistUserId);
        _identity.GetUserRolesAsync(existingArtistUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });
        _identity.GetTenantIdsAsync(existingArtistUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { otherStudioId }); // "artist" role, but for a DIFFERENT studio

        Func<Task> act = () => CreateSut()
            .Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage($"*{email}*");
    }

    [Fact]
    public async Task Handle_EmailBelongsToClientAccount_ThrowsBusinessRuleViolationException()
    {
        const string email = "client@example.com";
        Guid existingClientUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(existingClientUserId);
        _identity.GetUserRolesAsync(existingClientUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "client" });
        _identity.GetTenantIdsAsync(existingClientUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { _studioId }); // even a client of THIS studio must not become its artist

        Func<Task> act = () => CreateSut()
            .Handle(new CreateArtistCommand(new("New", "Artist", email, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage($"*{email}*");
    }

    [Fact]
    public async Task Handle_EmailBelongsToOrphanedArtistForThisStudio_ReusesExistingUserIdAndSucceeds()
    {
        const string email = "orphaned@studio.com";
        Guid orphanedUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(orphanedUserId);
        _identity.GetUserRolesAsync(orphanedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });
        _identity.GetTenantIdsAsync(orphanedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid> { _studioId }); // artist role, SAME studio — genuine recovery case

        ArtistResponse result = await CreateSut()
            .Handle(new CreateArtistCommand(new("Recovered", "Artist", email, null)), default);

        result.UserId.Should().Be(orphanedUserId);
        _db.Artists.Should().ContainSingle(a => a.Email == email && a.UserId == orphanedUserId);
    }

    // ── Freed-artist reuse guard (industry-standard fix, 2026-09-17) ───────────────
    // A "freed" artist held the "artist" role at some OTHER studio in the past, but was removed
    // (DeleteArtistHandler frees the tenant claim), leaving zero tenant claims. Must be
    // re-inviteable — permanently locking the account out is not how this SaaS category works.

    [Fact]
    public async Task Handle_EmailBelongsToFreedArtist_ReusesExistingUserIdAndSucceeds()
    {
        const string email = "freed-artist@studio.com";
        Guid freedUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(freedUserId);
        _identity.GetUserRolesAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });
        _identity.GetTenantIdsAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid>()); // artist role, zero tenant claims — freed, not orphaned

        ArtistResponse result = await CreateSut()
            .Handle(new CreateArtistCommand(new("Rejoined", "Artist", email, null)), default);

        result.UserId.Should().Be(freedUserId);
        _db.Artists.Should().ContainSingle(a => a.Email == email && a.UserId == freedUserId);
    }

    [Fact]
    public async Task Handle_EmailBelongsToFreedArtist_GrantsTenantClaimForThisStudio()
    {
        const string email = "freed-artist@studio.com";
        Guid freedUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(freedUserId);
        _identity.GetUserRolesAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });
        _identity.GetTenantIdsAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid>());

        await CreateSut().Handle(new CreateArtistCommand(new("Rejoined", "Artist", email, null)), default);

        await _identity.Received(1).EnsureTenantClaimAsync(freedUserId, _studioId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_EmailBelongsToFreedArtist_EnqueuesRejoiningInviteEmail()
    {
        const string email = "freed-artist@studio.com";
        Guid freedUserId = Guid.NewGuid();

        _identity.CreateUserAsync(email, Arg.Any<string>(), "artist", _studioId, Arg.Any<string>())
            .Returns((false, Guid.Empty, new[] { $"Username '{email}' is already taken." }));
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(freedUserId);
        _identity.GetUserRolesAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<string> { "artist" });
        _identity.GetTenantIdsAsync(freedUserId, Arg.Any<CancellationToken>())
            .Returns(new List<Guid>());

        ArtistResponse result = await CreateSut().Handle(new CreateArtistCommand(new("Rejoined", "Artist", email, null)), default);

        _scheduler.Received(1).EnqueueArtistInvite(result.Id, true);
    }

    [Fact]
    public async Task Handle_NewEmail_EnqueuesNonRejoiningInviteEmail()
    {
        CreateArtistRequest req = new("Rui", "Tavares", "rui@studio.com", null);

        ArtistResponse result = await CreateSut().Handle(new CreateArtistCommand(req), default);

        _scheduler.Received(1).EnqueueArtistInvite(result.Id, false);
    }

    [Fact]
    public async Task Handle_EmojiInFirstName_SavesTheArtist_AndPassesNoTypedTextToTheScheduler()
    {
        // The hangfire_ tables are 3-byte utf8: before 30 Nov 2026 this name reached job storage, the enqueue
        // threw after the save, and no invite was queued. Checked on the recorded call, not the signature, so a
        // string parameter added back later fails here.
        CreateArtistRequest req = new("Ana 🌸", "Lima", "ana@studio.com", null);

        ArtistResponse result = await CreateSut().Handle(new CreateArtistCommand(req), default);

        _db.Artists.Should().ContainSingle(a => a.Id == result.Id && a.FirstName == "Ana 🌸");
        ICall call = _scheduler.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IJobScheduler.EnqueueArtistInvite));
        call.GetArguments().Should().NotContain(a => a is string, "only ids and flags may reach job storage");
        call.GetArguments()[0].Should().Be(result.Id);
    }
}
