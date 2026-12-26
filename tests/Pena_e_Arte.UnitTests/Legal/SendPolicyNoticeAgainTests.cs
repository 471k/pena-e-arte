using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Legal.PolicyNoticeTestData;

namespace Pena_e_Arte.UnitTests.Legal;

// NOTICE-SEND-AGAIN: accounts whose three tries are used up get them back. The job sends, inside its limits.
public class SendPolicyNoticeAgainTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Now = Start.UtcDateTime;
    private static readonly TimeSpan Second = TimeSpan.FromSeconds(1);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly MutableTimeProvider _clock = new(Start);
    private readonly ListLogger<SendPolicyNoticeAgainHandler> _logger = new();
    private readonly List<Guid> _open = [];

    public SendPolicyNoticeAgainTests() =>
        _identity.GetOpenAccountIdsAsync(Arg.Any<CancellationToken>()).Returns(_ => _open.ToList());

    /// <summary>A receipt with this many tries, the last one at <paramref name="lastTry"/>.</summary>
    private static PolicyNoticeReceipt Tried(int tries, DateTime lastTry, PolicyNoticeEmailState end, Guid? userId = null, string key = PolicyNotices.Key)
    {
        PolicyNoticeReceipt receipt = PolicyNoticeReceipt.Create(key, userId ?? Guid.NewGuid(), needsEmail: true, Now.AddDays(-1));
        for (int i = 0; i < tries; i++) receipt.StartSending(lastTry);
        if (end == PolicyNoticeEmailState.Failed) receipt.MarkFailed(lastTry);
        if (end == PolicyNoticeEmailState.Sent) receipt.MarkSent(lastTry);
        return receipt;
    }

    private Guid UsedUp(bool isOpen = true, string key = PolicyNotices.Key, PolicyNoticeEmailState end = PolicyNoticeEmailState.Failed)
    {
        Guid id = Guid.NewGuid();
        if (isOpen) _open.Add(id);
        _db.PolicyNoticeReceipts.Add(Tried(3, Now.AddHours(-2), end, id, key));
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        return id;
    }

    private async Task<int> AskAsync(IPolicyNoticeSettings? settings = null, SendPolicyNoticeAgainCommand? command = null)
    {
        PolicyNoticeSentAgainResponse answer = await new SendPolicyNoticeAgainHandler(_db, _identity, settings ?? Settings(), _clock, _logger)
            .Handle(command ?? new SendPolicyNoticeAgainCommand(), default);
        _db.ChangeTracker.Clear();
        return answer.Accounts;
    }

    private PolicyNoticeReceipt Of(Guid userId) => _db.PolicyNoticeReceipts.AsNoTracking().Single(r => r.UserId == userId);

    // ---- the receipt ----

    [Theory]
    [InlineData(3, PolicyNoticeEmailState.Failed, 0, true)]
    [InlineData(3, PolicyNoticeEmailState.Sending, 0, true)] // nobody recorded how the last try ended
    [InlineData(3, PolicyNoticeEmailState.Failed, 1, false)] // a second less than an hour ago: that try may still be running
    [InlineData(3, PolicyNoticeEmailState.Sending, 1, false)]
    [InlineData(2, PolicyNoticeEmailState.Failed, 0, false)] // the job tries this one itself
    [InlineData(3, PolicyNoticeEmailState.Sent, 0, false)]
    public void TryAgain_OnlyOnceEveryTryIsUsedUp_AndTheLastOneIsOver(int tries, PolicyNoticeEmailState end, int secondsLater, bool helps)
    {
        DateTime lastTry = Now - PolicyNoticeReceipt.RetryAfter + (secondsLater * Second);
        PolicyNoticeReceipt receipt = Tried(tries, lastTry, end);

        receipt.HasGivenUp(Now).Should().Be(helps);
        receipt.TryAgain(Now).Should().Be(helps);

        receipt.EmailState.Should().Be(helps ? PolicyNoticeEmailState.Pending : end);
        receipt.Attempts.Should().Be(helps ? 0 : tries);
        receipt.LastAttemptAt.Should().Be(lastTry, "when it was last tried stays true");
        receipt.TryAgain(Now).Should().BeFalse("the second click finds nothing to do");
    }

    [Fact]
    public void AnAccountThatNeedsNoEmail_IsNotTriedAgain()
    {
        PolicyNoticeReceipt receipt = Tried(3, Now.AddHours(-2), PolicyNoticeEmailState.Failed);
        receipt.FollowAccount(isOpen: false, Now);

        receipt.TryAgain(Now).Should().BeFalse();
        receipt.EmailState.Should().Be(PolicyNoticeEmailState.NotNeeded);
    }

    // ---- the command ----

    [Fact]
    public async Task OnlyOpenAccounts_OfThisNotice_AreTriedAgain_AndASecondClickFindsNothing()
    {
        Guid failed = UsedUp();
        Guid stuck = UsedUp(end: PolicyNoticeEmailState.Sending);
        Guid closed = UsedUp(isOpen: false);
        Guid older = UsedUp(key: "privacy-an-older-one");

        (await AskAsync()).Should().Be(2);

        foreach (Guid id in new[] { failed, stuck })
            Of(id).Should().Match<PolicyNoticeReceipt>(r => r.EmailState == PolicyNoticeEmailState.Pending && r.Attempts == 0);
        foreach (Guid id in new[] { closed, older })
            Of(id).Should().Match<PolicyNoticeReceipt>(r => r.EmailState == PolicyNoticeEmailState.Failed && r.Attempts == 3);
        _logger.Entries.Should().ContainSingle().Which.Message.Should().Contain("2 accounts").And.NotContain(failed.ToString());

        (await AskAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("2027-01-20", false)]
    public async Task SwitchedOff_IsRefused_AndNothingChanges(string? date, bool emails)
    {
        Guid person = UsedUp();

        await FluentActions.Awaiting(() => AskAsync(Settings(date, emails)))
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("The notice isn't switched on.");

        Of(person).Attempts.Should().Be(3);
    }

    [Fact]
    public async Task FromTheLastDayForEmailsOn_ItIsRefused()
    {
        Guid person = UsedUp();
        DateTime deadline = new PolicyNoticeSchedule(new DateOnly(2027, 1, 20)).EmailDeadlineUtc;

        _clock.Advance(deadline - Now);
        await FluentActions.Awaiting(() => AskAsync())
            .Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("The last day for emails is over.");
        Of(person).Attempts.Should().Be(3);

        _clock.Advance(-Second);
        (await AskAsync()).Should().Be(1, "a second earlier it still helps");
    }

    // ---- the audit log ----

    [Fact]
    public async Task TheAuditLogSaysHowMany_NeverWho_AndNothingWhenNothingChanged()
    {
        Guid person = UsedUp();
        UsedUp();
        ICurrentUser admin = Substitute.For<ICurrentUser>();
        admin.UserId.Returns(Guid.NewGuid());
        admin.Role.Returns("admin");
        AuditLogBehavior<SendPolicyNoticeAgainCommand, PolicyNoticeSentAgainResponse> audit = new(_db, admin, Substitute.For<ICurrentTenant>());

        async Task ClickAsync()
        {
            SendPolicyNoticeAgainCommand command = new();
            RequestHandlerDelegate<PolicyNoticeSentAgainResponse> next = async _ => new PolicyNoticeSentAgainResponse(await AskAsync(command: command));
            await audit.Handle(command, next, default);
        }

        await ClickAsync();
        await ClickAsync();

        AuditLogEntry entry = _db.AuditLogEntries.Should().ContainSingle().Subject;
        entry.Should().Match<AuditLogEntry>(e =>
            e.Action == "PolicyNotice.SentAgain" && e.TargetType == AuditTargetTypes.Platform && e.TargetId == Guid.Empty && e.StudioId == null);
        entry.Metadata.Should().Be($$"""{"notice":"{{PolicyNotices.Key}}","accounts":2}""").And.NotContain(person.ToString());
    }

    // ---- and then the job ----

    [Fact]
    public async Task TheJobThenTriesThreeTimesMore_InsideTheDailyLimit()
    {
        List<Guid> people = [UsedUp(), UsedUp(), UsedUp()];
        INotificationService notifications = Substitute.For<INotificationService>();
        _identity.GetUserEmailAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => $"{call.Arg<Guid>():N}@example.test");
        int tries = 0;
        notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns<Task>(_ => { tries++; throw new HttpRequestException("the provider is down"); });

        async Task<PolicyNoticeRun> RunAsync(int maxPerDay = 40)
        {
            PolicyNoticeRun run = await new SendPolicyNoticeEmailsHandler(
                    _db, _identity, notifications, Settings(maxPerDay: maxPerDay), _clock, NullLogger<SendPolicyNoticeEmailsHandler>.Instance)
                .Handle(new SendPolicyNoticeEmailsCommand(), default);
            _db.ChangeTracker.Clear();
            return run;
        }

        await RunAsync();
        tries.Should().Be(0, "used up is used up, until the admin says so");

        (await AskAsync()).Should().Be(3);
        for (int hour = 0; hour < 5; hour++)
        {
            await RunAsync();
            _clock.Advance(TimeSpan.FromHours(1));
        }
        tries.Should().Be(9, "three tries for each of the three, not more");

        (await AskAsync()).Should().Be(3);
        notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        (await RunAsync(maxPerDay: 2)).Should().Match<PolicyNoticeRun>(r => r.Sent == 2 && r.Waiting == 1 && r.RoomLeft == 0);
        people.Count(p => Of(p).EmailState == PolicyNoticeEmailState.Sent).Should().Be(2);
    }
}
