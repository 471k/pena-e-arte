using System.Text.Json;
using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>AUTH-SECOND-STEP: somebody lost the phone and the recovery codes. An admin helps an owner, the command on the
/// server helps an admin, and neither works for anybody else.</summary>
public class TwoStepByAdminTests
{
    private const string OwnerEmail = "owner@example.com";
    private static readonly TurnOffOwnerTwoStepRequest Because = new("  Called back on the studio's number  ");

    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly Guid _adminId = Guid.NewGuid();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ITwoStepService _twoStep = Substitute.For<ITwoStepService>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IEmailRenderer _renderer = Substitute.For<IEmailRenderer>();
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly TwoStepNews _news;

    public TwoStepByAdminTests()
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = "Ink Soul", Slug = "ink-soul", OwnerEmail = OwnerEmail });
        _db.SaveChanges();
        _identity.GetUserEmailAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((string?)null);
        Account(_ownerId, OwnerEmail, [_studioId], "owner");
        Account(_adminId, "admin@example.com", [], "admin");
        _user.UserId.Returns(_adminId);
        _user.Role.Returns("admin");
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");
        _renderer.RenderTwoStepNews(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(call => string.Join('|', call.Args()));
        _news = new TwoStepNews(_db, _identity, _twoStep, _renderer, _notifications, settings, NullLogger<TwoStepNews>.Instance);
    }

    private void Account(Guid id, string email, Guid[] studios, params string[] roles)
    {
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(id);
        _identity.GetUserEmailAsync(id, Arg.Any<CancellationToken>()).Returns(email);
        _identity.GetUserRolesAsync(id, Arg.Any<CancellationToken>()).Returns(roles);
        _identity.GetTenantIdsAsync(id, Arg.Any<CancellationToken>()).Returns(studios);
        _twoStep.GetStatusAsync(id, Arg.Any<CancellationToken>()).Returns(new TwoStepStatus(true, DateTime.UnixEpoch, 10));
        _twoStep.TurnOffAsync(id, Arg.Any<CancellationToken>()).Returns(id);
    }

    private async Task TurnOffForOwnerAsync()
    {
        TurnOffOwnerTwoStepCommand command = new(_studioId, Because);
        TurnOffOwnerTwoStepHandler handler = new(_db, _identity, _twoStep, _news);
        await new AuditLogBehavior<TurnOffOwnerTwoStepCommand, Unit>(_db, _user, Substitute.For<ICurrentTenant>())
            .Handle(command, async ct => { await handler.Handle(command, ct); return Unit.Value; }, default);
    }

    private Task<TwoStepOnServer> TurnOffOnServerAsync(Guid userId)
    {
        _user.UserId.Returns(Guid.Empty);
        _user.Role.Returns(string.Empty);
        TurnOffTwoStepOnServerCommand command = new(userId);
        TurnOffTwoStepOnServerHandler handler = new(_identity, _twoStep, _user, _news);
        return new AuditLogBehavior<TurnOffTwoStepOnServerCommand, TwoStepOnServer>(_db, _user, Substitute.For<ICurrentTenant>())
            .Handle(command, ct => handler.Handle(command, ct), default);
    }

    [Fact]
    public async Task AnAdmin_SwitchesItOffForAnOwner_WithAReasonOnRecord_AndTheOwnerIsTold()
    {
        await TurnOffForOwnerAsync();

        await _twoStep.Received(1).TurnOffAsync(_ownerId, Arg.Any<CancellationToken>());
        AuditLogEntry entry = _db.AuditLogEntries.Local.Should().ContainSingle().Subject;
        (entry.Action, entry.ActorUserId, entry.TargetType, entry.TargetId, entry.StudioId)
            .Should().Be((AuditActions.TwoStepDisabledByAdmin, _adminId, AuditTargetTypes.User, _ownerId, (Guid?)_studioId));
        JsonDocument.Parse(entry.Metadata).RootElement.GetProperty("reason").GetString().Should().Be("Called back on the studio's number");
        await _notifications.Received(1).SendEmailAsync(OwnerEmail, "Two-step sign-in was switched off",
            Arg.Is<string>(body => body.Contains("Our team") && body.Contains("https://app.example.test/account/devices")), Arg.Any<CancellationToken>());
        await _identity.DidNotReceive().EndEverySessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AnOwnerWhoIsAnAdminToo_IsLeftAlone()
    {
        Account(_ownerId, OwnerEmail, [_studioId], "owner", "admin");

        await FluentActions.Awaiting(TurnOffForOwnerAsync).Should().ThrowAsync<ForbiddenException>();

        await NothingHappenedAsync();
    }

    [Theory]
    [InlineData("client", true)]  // no owner any more
    [InlineData("owner", false)]  // an owner, but of another studio
    public async Task WhoeverHoldsTheOldAddressNow_IsNotTheOwner(string role, bool ofThisStudio)
    {
        Guid stranger = Guid.NewGuid(), owner = Guid.NewGuid();
        Account(owner, "new-address@example.com", [_studioId], "owner");
        Account(stranger, OwnerEmail, ofThisStudio ? [_studioId] : [Guid.NewGuid()], role);
        _identity.GetStudioOwnerUserIdAsync(_studioId, Arg.Any<CancellationToken>()).Returns(owner);

        await TurnOffForOwnerAsync();

        await _twoStep.DidNotReceive().TurnOffAsync(stranger, Arg.Any<CancellationToken>());
        await _twoStep.Received(1).TurnOffAsync(owner, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutAnOwner_WithoutAStudio_OrWhenItIsOff_ItSaysSo_AndRecordsNothing()
    {
        _twoStep.TurnOffAsync(_ownerId, Arg.Any<CancellationToken>()).Returns((Guid?)null);
        await FluentActions.Awaiting(TurnOffForOwnerAsync).Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*isn't on*");

        _identity.GetUserIdByEmailAsync(OwnerEmail, Arg.Any<CancellationToken>()).Returns((Guid?)null);
        await FluentActions.Awaiting(TurnOffForOwnerAsync).Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("*no owner account*");

        _db.Studios.Remove(_db.Studios.Local.Single());
        await _db.SaveChangesAsync();
        await FluentActions.Awaiting(TurnOffForOwnerAsync).Should().ThrowAsync<NotFoundException>();

        _db.AuditLogEntries.Local.Should().BeEmpty();
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("Lost phone", true)]
    [InlineData("  ab   ", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void AReasonIsNeeded(string? reason, bool isValid) =>
        new TurnOffOwnerTwoStepValidator().Validate(new TurnOffOwnerTwoStepCommand(_studioId, new TurnOffOwnerTwoStepRequest(reason!)))
            .IsValid.Should().Be(isValid);

    [Fact]
    public async Task OnTheServer_AnAdminsStepGoes_WithEverySession_AndIsOnRecord()
    {
        (await TurnOffOnServerAsync(_adminId)).Should().Be(TwoStepOnServer.SwitchedOff);

        Received.InOrder(() =>
        {
            _identity.EndEverySessionAsync(_adminId, Arg.Any<CancellationToken>());
            _twoStep.TurnOffAsync(_adminId, Arg.Any<CancellationToken>());
        });
        AuditLogEntry entry = _db.AuditLogEntries.Local.Should().ContainSingle().Subject;
        (entry.Action, entry.ActorUserId, entry.TargetId, entry.Metadata)
            .Should().Be((AuditActions.TwoStepDisabledOnServer, Guid.Empty, _adminId, "{}"));
        await _notifications.Received(1).SendEmailAsync("admin@example.com", "Two-step sign-in was switched off",
            Arg.Is<string>(body => body.Contains("on our server")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OnTheServer_ItChangesNothing_WhenNothingIsOn_OrForAnybodyWhoIsNoAdmin()
    {
        _twoStep.GetStatusAsync(_adminId, Arg.Any<CancellationToken>()).Returns(new TwoStepStatus(false, null, 0));

        (await TurnOffOnServerAsync(_adminId)).Should().Be(TwoStepOnServer.WasNotOn);
        (await TurnOffOnServerAsync(_ownerId)).Should().Be(TwoStepOnServer.NotAnAdmin);
        (await TurnOffOnServerAsync(Guid.NewGuid())).Should().Be(TwoStepOnServer.NoSuchAccount);

        await NothingHappenedAsync();
        new TurnOffTwoStepOnServerValidator().Validate(new TurnOffTwoStepOnServerCommand(Guid.Empty)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task TheServersCommand_IsRefusedForWhoeverIsSignedIn_AndNoEndpointSendsIt()
    {
        _user.IsAuthenticated.Returns(true);
        await FluentActions.Awaiting(() => TurnOffOnServerAsync(_adminId)).Should().ThrowAsync<ForbiddenException>();
        await NothingHappenedAsync();

        string api = Path.Combine(RepoRoot(), "Pena_e_Arte.API");
        Directory.EnumerateFiles(api, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(file => File.ReadAllText(file).Contains(nameof(TurnOffTwoStepOnServerCommand), StringComparison.Ordinal))
            .Select(Path.GetFileName).Should().Equal("TurnOffTwoStepCommandLine.cs");
    }

    private async Task NothingHappenedAsync()
    {
        await _twoStep.DidNotReceive().TurnOffAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        await _identity.DidNotReceive().EndEverySessionAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        _db.AuditLogEntries.Local.Should().BeEmpty();
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    private static string RepoRoot()
    {
        DirectoryInfo? folder = new(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "Pena_e_Arte.API"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The repo wasn't found above the test's folder.");
    }
}
