using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

public class SwitchStudioHandlerTests
{
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly FakeCurrentUser _currentUser = FakeCurrentUser.Client();

    private SwitchStudioHandler CreateSut() => new(
        _db, _identity, _currentUser, ConfirmedAccounts.Linker(_db, _identity), NullLogger<SwitchStudioHandler>.Instance);

    private void IdentityIssuesTokens() =>
        _identity.IssueTokensForTenantAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((true, "access-token", "refresh-token", (string?)null));

    [Fact]
    public async Task Handle_TargetStudioNotFound_ThrowsNotFoundException()
    {
        IdentityIssuesTokens();

        Func<Task> act = () => CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(Guid.NewGuid())), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_ExistingMembership_DoesNotCreateNewClientRow()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId });
        Client existing = new()
        {
            StudioId = studioId,
            UserId = _currentUser.UserId,
            FirstName = "Ana",
            LastName = "Rossi",
            Email = "ana@example.com",
        };
        _db.Clients.Add(existing);
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();

        SwitchStudioResponse response = await CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        response.IsNewMembership.Should().BeFalse();
        _db.Clients.Count(c => c.StudioId == studioId && c.UserId == _currentUser.UserId).Should().Be(1);
    }

    [Fact]
    public async Task Handle_NoExistingMembership_CreatesClientRowFromTemplate()
    {
        Guid homeStudioId = Guid.NewGuid();
        Guid targetStudioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = targetStudioId });
        Client template = new()
        {
            StudioId = homeStudioId,
            UserId = _currentUser.UserId,
            FirstName = "Ana",
            LastName = "Rossi",
            Email = "ana@example.com",
            Phone = "555-1234",
        };
        _db.Clients.Add(template);
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();
        _identity.HasClientAccount(_currentUser.UserId, "ana@example.com", confirmed: false, homeStudioId);

        SwitchStudioResponse response = await CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(targetStudioId)), default);

        response.IsNewMembership.Should().BeTrue();
        Client created = _db.Clients.Single(c => c.StudioId == targetStudioId);
        created.UserId.Should().Be(_currentUser.UserId);
        created.FirstName.Should().Be("Ana");
        created.LastName.Should().Be("Rossi");
        created.Email.Should().Be("ana@example.com");
        created.Phone.Should().Be("555-1234");
    }

    [Fact]
    public async Task Handle_UserHasNoClientRowAnywhere_CreatesClientRowFromTheAccountsEmail()
    {
        // A studio-less registrant (see RegisterUserHandler) has zero Client rows
        // anywhere — this is their first-ever studio membership, seeded from the
        // account's own email rather than a template Client row.
        Guid targetStudioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = targetStudioId });
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();

        FakeCurrentUser currentUser = new(Guid.NewGuid(), "client", "ana@example.com");
        _identity.HasClientAccount(currentUser.UserId, "ana@example.com", confirmed: false);
        SwitchStudioHandler sut = new(
            _db, _identity, currentUser, ConfirmedAccounts.Linker(_db, _identity), NullLogger<SwitchStudioHandler>.Instance);

        SwitchStudioResponse response = await sut.Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(targetStudioId)), default);

        response.IsNewMembership.Should().BeTrue();
        Client created = _db.Clients.Single(c => c.StudioId == targetStudioId && c.UserId == currentUser.UserId);
        created.Email.Should().Be("ana@example.com");
        created.FirstName.Should().Be("ana");
        created.LastName.Should().Be(string.Empty);
    }

    [Fact]
    public async Task Handle_UserHasNoClientRowAnywhereAndNoEmail_ThrowsBusinessRuleViolationException()
    {
        Guid targetStudioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = targetStudioId });
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();

        FakeCurrentUser currentUser = new(Guid.NewGuid(), "client", null);
        SwitchStudioHandler sut = new(
            _db, _identity, currentUser, ConfirmedAccounts.Linker(_db, _identity), NullLogger<SwitchStudioHandler>.Instance);

        Func<Task> act = () => sut.Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(targetStudioId)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_ValidSwitch_EnsuresClaimAndIssuesTokensForTargetStudio()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId });
        _db.Clients.Add(new Client
        {
            StudioId = studioId,
            UserId = _currentUser.UserId,
            FirstName = "Ana",
            LastName = "Rossi",
            Email = "ana@example.com",
        });
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();

        await CreateSut().Handle(new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        await _identity.Received(1).EnsureTenantClaimAsync(_currentUser.UserId, studioId, Arg.Any<CancellationToken>());
        await _identity.Received(1).IssueTokensForTenantAsync(_currentUser.UserId, studioId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TheStudioHasARecordForTheAccountsEmail_Confirmed_LinksIt_AndKeepsWhatTheStudioWrote()
    {
        (Guid studioId, Client record) = await StudioWithRecordAsync(confirmed: true);

        SwitchStudioResponse response = await CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        response.IsNewMembership.Should().BeFalse();
        _db.Clients.Should().ContainSingle().Which.UserId.Should().Be(_currentUser.UserId);
        record.FirstName.Should().Be("Anna");
        record.Phone.Should().Be("555-9999");
        await _identity.Received(1).IssueTokensForTenantAsync(_currentUser.UserId, studioId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_TheStudioHasARecordForTheAccountsEmail_NotConfirmed_AsksToConfirm_AndWritesNothing()
    {
        (Guid studioId, Client record) = await StudioWithRecordAsync(confirmed: false);

        Func<Task> act = () => CreateSut().Handle(new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        await act.Should().ThrowAsync<EmailNotConfirmedException>();
        await NothingWrittenAsync(record, expectedUserId: null);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Handle_TheRecordIsDeletedOrSomeoneElses_SaysSo_AndWritesNothing(bool deleted)
    {
        (Guid studioId, Client record) = await StudioWithRecordAsync(confirmed: true);
        Guid? someoneElse = deleted ? null : Guid.NewGuid();
        record.UserId = someoneElse;
        record.DeletedAt = deleted ? new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc) : null;
        await _db.SaveChangesAsync();

        Func<Task> act = () => CreateSut().Handle(new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        await act.Should().ThrowAsync<ConflictException>()
            .WithMessage("This studio already uses your email for another client. Ask the studio to sort it out.");
        await NothingWrittenAsync(record, expectedUserId: someoneElse);
    }

    private async Task<(Guid StudioId, Client Record)> StudioWithRecordAsync(bool confirmed)
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId });
        Client record = new()
        {
            StudioId = studioId,
            FirstName = "Anna",
            LastName = "R.",
            Email = "ana@example.com",
            Phone = "555-9999",
        };
        _db.Clients.Add(record);
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();
        _identity.HasClientAccount(_currentUser.UserId, "ana@example.com", confirmed);
        // The linker reads the studios after the claim was added, as the real service would.
        _identity.When(i => i.EnsureTenantClaimAsync(_currentUser.UserId, studioId, Arg.Any<CancellationToken>()))
            .Do(_ => _identity.GetTenantIdsAsync(_currentUser.UserId, Arg.Any<CancellationToken>()).Returns([studioId]));
        return (studioId, record);
    }

    private async Task NothingWrittenAsync(Client record, Guid? expectedUserId)
    {
        _db.Clients.Should().ContainSingle();
        record.UserId.Should().Be(expectedUserId);
        await _identity.DidNotReceiveWithAnyArgs().EnsureTenantClaimAsync(default, default, default);
        await _identity.DidNotReceiveWithAnyArgs().IssueTokensForTenantAsync(default, default, default);
    }

    [Fact]
    public async Task Handle_CallerSessionEnded_Throws401_AndCreatesNoMembership()
    {
        // SESS1: a device that signed out still holds a valid access token for a few minutes.
        Guid targetStudioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = targetStudioId });
        await _db.SaveChangesAsync();
        IdentityIssuesTokens();
        _identity.IsCallerSessionEndedAsync(_currentUser.UserId, Arg.Any<CancellationToken>()).Returns(true);

        Func<Task> act = () => CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(targetStudioId)), default);

        await act.Should().ThrowAsync<SessionEndedException>()
            .WithMessage(SessionEndedException.SessionEndedMessage);
        _db.Clients.Should().BeEmpty();
        await _identity.DidNotReceiveWithAnyArgs().EnsureTenantClaimAsync(default, default, default);
        await _identity.DidNotReceiveWithAnyArgs().IssueTokensForTenantAsync(default, default, default);
    }

    [Fact]
    public async Task Handle_IdentityIssuanceFails_ThrowsBusinessRuleViolationException()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId });
        _db.Clients.Add(new Client
        {
            StudioId = studioId,
            UserId = _currentUser.UserId,
            FirstName = "Ana",
            LastName = "Rossi",
            Email = "ana@example.com",
        });
        await _db.SaveChangesAsync();
        _identity.IssueTokensForTenantAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((false, (string?)null, (string?)null, "User not found."));

        Func<Task> act = () => CreateSut().Handle(
            new SwitchStudioCommand(new SwitchStudioRequest(studioId)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("User not found.");
    }
}
