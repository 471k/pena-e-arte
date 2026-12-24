using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Auth.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Auth;

/// <summary>
/// SIGNUP-CLEANUP (21 Dec 2026): the independent-artist sign-up creates the account before its studio, so a studio that
/// can't be saved used to leave an owner account with no studio behind. It now deletes the account, exactly as
/// RegisterStudioOwnerHandler does (RegisterStudioOwnerHandlerTests has the same five cases).
/// </summary>
public class RegisterSoloArtistSaveFailureTests
{
    private const string Email = "solo@example.com";

    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly ListLogger<RegisterSoloArtistHandler> _logger = new();
    private readonly Guid _userId = Guid.NewGuid();
    private FakeDbContext _db = WithFreePlan(FakeDbContext.Create());

    public RegisterSoloArtistSaveFailureTests()
    {
        _appSettings.BaseUrl.Returns("https://app.test");
        _identity.GenerateEmailConfirmationTokenAsync(Arg.Any<Guid>()).Returns("token");
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns((true, _userId, Array.Empty<string>()));
    }

    private Task Register(CancellationToken ct = default) =>
        new RegisterSoloArtistHandler(_db, _identity, _emailRenderer, _notifications, _appSettings, Substitute.For<IAuthMailPace>(), _logger)
            .Handle(new RegisterSoloArtistCommand(new RegisterSoloArtistRequest(Email, "Password1!", "Jane", "Doe")), ct);

    [Fact]
    public async Task SaveFails_DeletesTheNewAccountAndRethrows_NoVerificationEmail()
    {
        DbUpdateException failure = new("simulated");
        _db = WithFreePlan(FakeDbContext.CreateWith(new FailStudioInserts(failure)));

        Func<Task> act = () => Register();

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        await _identity.Received(1).DeleteUserAsync(_userId, CancellationToken.None);
        _db.Studios.Should().BeEmpty();
        _db.StudioHours.Should().BeEmpty();
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task SaveFails_TheRefusedRowsAreForgotten_SoTheSharedContextCanSaveAgain()
    {
        _db = WithFreePlan(FakeDbContext.CreateWith(new FailStudioInserts(new DbUpdateException("simulated"))));
        int waitingWhenDeleted = -1;
        _identity.DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            waitingWhenDeleted = _db.ChangeTracker.Entries().Count(e => e.State == EntityState.Added);
            return Task.CompletedTask;
        });

        await FluentActions.Awaiting(() => Register()).Should().ThrowAsync<DbUpdateException>();

        waitingWhenDeleted.Should().Be(0);
    }

    [Fact]
    public async Task RequestCancelledDuringTheSave_TheAccountIsDeletedAnyway()
    {
        using CancellationTokenSource cts = new();
        _identity.CreateUserAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<string?>())
            .Returns(_ =>
            {
                cts.Cancel(); // the visitor closes the tab right after the account was made
                return (true, _userId, Array.Empty<string>());
            });

        Func<Task> act = () => Register(cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
        await _identity.Received(1).DeleteUserAsync(_userId, CancellationToken.None);
    }

    [Fact]
    public async Task SaveFailsAndTheDeleteFailsToo_TheFirstErrorComesOut_AndTheWarningHasIdsOnly()
    {
        DbUpdateException failure = new("simulated");
        _db = WithFreePlan(FakeDbContext.CreateWith(new FailStudioInserts(failure)));
        _identity.DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("database gone"));

        Func<Task> act = () => Register();

        (await act.Should().ThrowAsync<DbUpdateException>()).Which.Should().BeSameAs(failure);
        string warning = _logger.Entries.Should().ContainSingle(l => l.Level == LogLevel.Warning).Which.Message;
        warning.Should().Contain(_userId.ToString());
        _logger.Entries.Should().NotContain(l =>
            l.Message.Contains(Email, StringComparison.OrdinalIgnoreCase) || l.Message.Contains("Jane"));
    }

    [Fact]
    public async Task SaveReportsAFailureAfterTheStudioWasStored_TheAccountIsKept()
    {
        _db = WithFreePlan(FakeDbContext.CreateWith(new FailAfterTheSave()));

        await FluentActions.Awaiting(() => Register()).Should().ThrowAsync<TimeoutException>();

        _db.ChangeTracker.Clear();
        _db.Studios.Should().ContainSingle(s => s.IsSolo);
        await _identity.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    private static FakeDbContext WithFreePlan(FakeDbContext db)
    {
        db.Plans.Add(new Plan { Id = Guid.NewGuid(), Name = "Free", MaxArtists = 1 });
        db.SaveChanges();
        return db;
    }

    private sealed class FailStudioInserts(Exception failure) : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<Studio>().Any(e => e.State == EntityState.Added)
                ? throw failure
                : ValueTask.FromResult(result);
    }

    private sealed class FailAfterTheSave : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default) =>
            eventData.Context!.ChangeTracker.Entries<Studio>().Any()
                ? throw new TimeoutException("the connection dropped before the answer")
                : ValueTask.FromResult(result);
    }
}
