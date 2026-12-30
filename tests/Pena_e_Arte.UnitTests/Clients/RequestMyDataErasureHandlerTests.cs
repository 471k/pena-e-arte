using FluentAssertions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

public class RequestMyDataErasureHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly Guid _studioId = Guid.NewGuid();

    private readonly IR2Service _r2 = Pena_e_Arte.Tests.Shared.FakeStorage.Create();

    private RequestMyDataErasureHandler CreateSut() => new(_db, _currentUser, _identity, _r2,
        Microsoft.Extensions.Logging.Abstractions.NullLogger<RequestMyDataErasureHandler>.Instance);

    [Fact]
    public async Task Handle_ErasesOnlyTheCallersOwnData_NeverAnotherClients()
    {
        Guid myUserId = Guid.NewGuid();
        (Guid myClientId, Guid myFormId) = await SeedClientWithData(myUserId);
        (Guid otherClientId, Guid otherFormId) = await SeedClientWithData(Guid.NewGuid());

        _currentUser.UserId.Returns(myUserId);

        await CreateSut().Handle(new RequestMyDataErasureCommand(), default);

        // My data soft-deleted and the account marked for anonymization + login disabled.
        _db.ConsentForms.Single(f => f.Id == myFormId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == myClientId).DeletedAt.Should().NotBeNull();
        _db.Clients.Single(c => c.Id == myClientId).ErasureRequestedAt.Should().NotBeNull();
        await _identity.Received(1).DisableLoginAsync(myUserId, Arg.Any<CancellationToken>());

        // The OTHER client's data is completely untouched (IDOR-proof: no id from the request).
        _db.ConsentForms.Single(f => f.Id == otherFormId).DeletedAt.Should().BeNull();
        _db.ClientProfiles.Single(p => p.ClientId == otherClientId).DeletedAt.Should().BeNull();
        _db.Clients.Single(c => c.Id == otherClientId).ErasureRequestedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_CallerBelongsToTwoStudios_ErasesBothAndDisablesLoginOnce()
    {
        Guid myUserId = Guid.NewGuid();
        (Guid clientAId, Guid formAId) = await SeedClientWithData(myUserId, Guid.NewGuid());
        (Guid clientBId, Guid formBId) = await SeedClientWithData(myUserId, Guid.NewGuid());
        _currentUser.UserId.Returns(myUserId);

        await CreateSut().Handle(new RequestMyDataErasureCommand(), default);

        _db.Clients.Single(c => c.Id == clientAId).ErasureRequestedAt.Should().NotBeNull();
        _db.Clients.Single(c => c.Id == clientBId).ErasureRequestedAt.Should().NotBeNull();
        _db.ConsentForms.Single(f => f.Id == formAId).DeletedAt.Should().NotBeNull();
        _db.ConsentForms.Single(f => f.Id == formBId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == clientAId).DeletedAt.Should().NotBeNull();
        _db.ClientProfiles.Single(p => p.ClientId == clientBId).DeletedAt.Should().NotBeNull();
        await _identity.Received(1).DisableLoginAsync(myUserId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_SetsResolvedClientId_FromCurrentUser_ForAudit()
    {
        Guid myUserId = Guid.NewGuid();
        (Guid myClientId, _) = await SeedClientWithData(myUserId);
        _currentUser.UserId.Returns(myUserId);

        RequestMyDataErasureCommand command = new();
        await CreateSut().Handle(command, default);

        command.ResolvedClientId.Should().Be(myClientId);
        command.AuditTargetId.Should().Be(myClientId);
    }

    [Fact]
    public async Task Handle_NoClientForCaller_ThrowsNotFound()
    {
        _currentUser.UserId.Returns(Guid.NewGuid());

        Func<Task> act = () => CreateSut().Handle(new RequestMyDataErasureCommand(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // ── EXPORT-WITHOUT-STUDIO: a client who belongs to no studio ─────────────────────────────────

    private Guid SignInWithoutStudio(string role = "client", params string[] rolesNow)
    {
        Guid me = Guid.NewGuid();
        _currentUser.UserId.Returns(me);
        _currentUser.Role.Returns(role);
        _identity.GetUserRolesAsync(me, Arg.Any<CancellationToken>()).Returns(rolesNow.Length == 0 ? [role] : rolesNow);
        return me;
    }

    private async Task<BookingDraft> SeedDraftWithPhoto(Guid userId)
    {
        BookingDraft draft = new() { StudioId = _studioId, UserId = userId, ExpiresAt = DateTime.UtcNow.AddDays(1) };
        draft.Attachments.Add(new BookingDraftAttachment
        {
            StudioId = _studioId,
            ImageUrl = Pena_e_Arte.Tests.Shared.FakeStorage.PrivateRef($"appointments/{Guid.NewGuid():N}.jpg"),
        });
        _db.BookingDrafts.Add(draft);
        await _db.SaveChangesAsync();
        return draft;
    }

    [Fact]
    public async Task WithoutAStudio_TheAccountGoesAtOnce_AndTheAuditNamesTheAccount()
    {
        Guid me = SignInWithoutStudio();
        await SeedDraftWithPhoto(me);
        RequestMyDataErasureCommand command = new();

        await CreateSut().Handle(command, default);

        _db.BookingDrafts.Should().BeEmpty();
        _db.BookingDraftAttachments.Should().BeEmpty();
        await _identity.Received(1).DeleteUserAsync(me, Arg.Any<CancellationToken>());
        await _identity.DidNotReceive().DisableLoginAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        (command.AuditTargetType, command.AuditTargetId, command.AffectedClientCount)
            .Should().Be((AuditTargetTypes.User, me, 0));
    }

    [Fact]
    public async Task WithoutAStudio_AFileThatCannotBeDeleted_LeavesEverythingInPlace()
    {
        Guid me = SignInWithoutStudio();
        await SeedDraftWithPhoto(me);
        _r2.DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("storage is down"));

        Func<Task> act = () => CreateSut().Handle(new RequestMyDataErasureCommand(), default);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>()).Which.Message
            .Should().Be("We couldn't delete everything just now. Try again in a few minutes.");
        _db.BookingDrafts.Should().ContainSingle();
        _db.BookingDraftAttachments.Should().ContainSingle();
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AStudioThatAppearsInTheMeantime_GetsItsThirtyDays()
    {
        Guid me = SignInWithoutStudio();
        await SeedDraftWithPhoto(me);
        // They book in another tab while the files go.
        _r2.When(r => r.DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())).Do(_ =>
        {
            if (_db.Clients.Any()) return;
            _db.Clients.Add(new Client { StudioId = _studioId, UserId = me, FirstName = "Test", LastName = "Client", Email = "t@test.com" });
            _db.SaveChanges();
        });
        RequestMyDataErasureCommand command = new();

        await CreateSut().Handle(command, default);

        Client client = _db.Clients.Single();
        client.ErasureRequestedAt.Should().NotBeNull();
        await _identity.Received(1).DisableLoginAsync(me, Arg.Any<CancellationToken>());
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        (command.AuditTargetType, command.AuditTargetId).Should().Be((AuditTargetTypes.Client, client.Id));
    }

    [Theory]
    [InlineData("owner", "owner")]
    [InlineData("artist", "artist")]
    [InlineData("admin", "admin")]
    [InlineData("client", "owner")] // registered a studio a minute ago; the token is still a client's
    [InlineData("client", "client", "artist")]
    public async Task OnlyAnAccountThatIsNothingButAClient_IsDeletedThisWay(string tokenRole, params string[] rolesNow)
    {
        Guid me = SignInWithoutStudio(tokenRole, rolesNow);
        await SeedDraftWithPhoto(me);

        Func<Task> act = () => CreateSut().Handle(new RequestMyDataErasureCommand(), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.BookingDrafts.Should().ContainSingle();
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private Task<(Guid ClientId, Guid FormId)> SeedClientWithData(Guid userId) =>
        SeedClientWithData(userId, _studioId);

    private async Task<(Guid ClientId, Guid FormId)> SeedClientWithData(Guid userId, Guid studioId)
    {
        Client client = new()
        {
            StudioId = studioId,
            UserId = userId,
            FirstName = "Test",
            LastName = "Client",
            Email = $"{Guid.NewGuid()}@test.com",
        };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();

        ConsentForm form = new()
        {
            StudioId = studioId,
            ClientId = client.Id,
            AppointmentId = Guid.NewGuid(),
            SignedAt = DateTime.UtcNow,
        };
        _db.ConsentForms.Add(form);
        _db.ClientProfiles.Add(new ClientProfile { StudioId = studioId, ClientId = client.Id });
        await _db.SaveChangesAsync();

        return (client.Id, form.Id);
    }
}
