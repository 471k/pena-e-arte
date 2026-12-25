using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Legal.PolicyNoticeTestData;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.4 and §6: everyone once, slowly, never only a part of the people, and rather twice than not at all.
public class SendPolicyNoticeEmailsTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 28, 10, 0, 0, TimeSpan.Zero);

    private readonly FailingSaveInterceptor _saves = new();
    private readonly FakeDbContext _db;
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly MutableTimeProvider _clock = new(Start);
    private readonly ListLogger<SendPolicyNoticeEmailsHandler> _logger = new();
    private readonly List<Guid> _open = [];
    private readonly List<string> _sentTo = [];
    private readonly HashSet<string> _refused = [];

    public SendPolicyNoticeEmailsTests()
    {
        _db = FakeDbContext.CreateWith(_saves);
        _identity.GetOpenAccountIdsAsync(Arg.Any<CancellationToken>()).Returns(_ => _open.ToList());
        _identity.GetUserEmailAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => AddressOf(call.Arg<Guid>()));
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string to = call.ArgAt<string>(0);
                if (_refused.Contains(to)) throw new HttpRequestException($"The provider refused {to}");
                _sentTo.Add(to);
                return Task.CompletedTask;
            });
    }

    private static string AddressOf(Guid userId) => $"{userId:N}@example.test";

    private List<Guid> OpenAccounts(int count)
    {
        List<Guid> added = Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToList();
        _open.AddRange(added);
        return added;
    }

    private async Task<PolicyNoticeRun> RunAsync(IPolicyNoticeSettings? settings = null, CancellationToken ct = default)
    {
        PolicyNoticeRun run = await new SendPolicyNoticeEmailsHandler(
                _db, _identity, _notifications, settings ?? Settings(), _clock, _logger)
            .Handle(new SendPolicyNoticeEmailsCommand(), ct);
        _db.ChangeTracker.Clear();
        return run;
    }

    private PolicyNoticeReceipt Of(Guid userId) => _db.PolicyNoticeReceipts.AsNoTracking().Single(r => r.UserId == userId);

    private void SeedStudioEmails(int count, DateTime sentAt)
    {
        for (int i = 0; i < count; i++)
            _db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = Guid.NewGuid(),
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Email,
                Body = "x",
                IsSuccess = true,
                SentAt = sentAt,
            });
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    // ---- switched off ----

    [Theory]
    [InlineData(null, true)]
    [InlineData("2027-01-20", false)]
    public async Task SwitchedOff_NothingIsSentOrWritten_AndOneLineSaysSo(string? date, bool emails)
    {
        OpenAccounts(2);

        PolicyNoticeRun run = await RunAsync(Settings(date, emails));

        run.Outcome.Should().Be(PolicyNoticeRunOutcome.Off);
        _sentTo.Should().BeEmpty();
        _db.PolicyNoticeReceipts.Should().BeEmpty();
        _logger.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Information);
    }

    // ---- everyone, once ----

    [Fact]
    public async Task EveryOpenAccount_GetsTheEmailOnce()
    {
        List<Guid> people = OpenAccounts(3);

        PolicyNoticeRun first = await RunAsync();
        PolicyNoticeRun second = await RunAsync();

        first.Should().Be(new PolicyNoticeRun(PolicyNoticeRunOutcome.Ran, Sent: 3, Failed: 0, Waiting: 0, RoomLeft: 37));
        second.Sent.Should().Be(0);
        _sentTo.Should().BeEquivalentTo(people.Select(AddressOf));
        await _notifications.Received(3).SendEmailAsync(
            Arg.Any<string>(), "Our Privacy Policy changes on 20 January 2027", PolicyNotices.EmailHtml(new DateOnly(2027, 1, 20)),
            Arg.Any<CancellationToken>());
        Of(people[0]).Should().BeEquivalentTo(
            new { NoticeKey = PolicyNotices.Key, EmailState = PolicyNoticeEmailState.Sent, Attempts = 1, EmailSentAt = Start.UtcDateTime });
    }

    [Fact]
    public async Task ANewAccount_BetweenTwoRuns_GetsItToo()
    {
        OpenAccounts(1);
        await RunAsync();
        Guid late = OpenAccounts(1).Single();

        (await RunAsync()).Sent.Should().Be(1);

        _sentTo.Last().Should().Be(AddressOf(late));
    }

    [Fact]
    public async Task ClosingTheNoticeInTheApp_DoesNotReplaceTheEmail()
    {
        Guid person = OpenAccounts(1).Single();
        PolicyNoticeReceipt closed = PolicyNoticeReceipt.Create(PolicyNotices.Key, person, needsEmail: true, Start.UtcDateTime);
        closed.Dismiss(Start.UtcDateTime);
        _db.PolicyNoticeReceipts.Add(closed);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        (await RunAsync()).Sent.Should().Be(1);

        Of(person).DismissedAt.Should().Be(Start.UtcDateTime);
    }

    // ---- closed accounts ----

    [Fact]
    public async Task AnAccountClosedMeanwhile_GetsNothing_AndOneOpenedAgainDoes()
    {
        List<Guid> people = OpenAccounts(2);
        await RunAsync(Settings(maxPerDay: 1));
        Guid reached = people.Single(p => Of(p).EmailState == PolicyNoticeEmailState.Sent);
        Guid waiting = people.Single(p => p != reached);

        _open.Clear();
        _clock.Advance(TimeSpan.FromDays(1));
        (await RunAsync(Settings(maxPerDay: 1))).Sent.Should().Be(0);
        Of(waiting).EmailState.Should().Be(PolicyNoticeEmailState.NotNeeded);
        Of(reached).EmailState.Should().Be(PolicyNoticeEmailState.Sent, "it did go out");

        _open.AddRange(people);
        (await RunAsync(Settings(maxPerDay: 1))).Sent.Should().Be(1);
        Of(waiting).EmailState.Should().Be(PolicyNoticeEmailState.Sent);
    }

    [Fact]
    public async Task AnAccountDeletedDuringTheRun_NeedsNoEmail()
    {
        List<Guid> people = OpenAccounts(2);
        _identity.GetUserEmailAsync(people[0], Arg.Any<CancellationToken>()).Returns((string?)null);

        PolicyNoticeRun run = await RunAsync();

        run.Should().Match<PolicyNoticeRun>(r => r.Sent == 1 && r.Failed == 0 && r.Waiting == 0);
        Of(people[0]).EmailState.Should().Be(PolicyNoticeEmailState.NotNeeded);
    }

    // ---- the date ----

    [Fact]
    public async Task TooLateToReachEveryone_NobodyGetsIt()
    {
        // 28 December, two a day: three people take two days, so 6 January is the earliest.
        OpenAccounts(3);

        PolicyNoticeRun run = await RunAsync(Settings("2027-01-05", maxPerDay: 2));

        run.Should().Be(new PolicyNoticeRun(PolicyNoticeRunOutcome.TooLate, Waiting: 3));
        _sentTo.Should().BeEmpty();
        _logger.Messages(LogLevel.Warning).Should().ContainSingle().Which.Should().Contain("01/06/2027");
        (await RunAsync(Settings("2027-01-06", maxPerDay: 2))).Sent.Should().Be(2);
    }

    [Fact]
    public async Task OnceStarted_ItGoesOn_EvenIfNewAccountsNoLongerFit()
    {
        OpenAccounts(2);
        await RunAsync(Settings("2027-01-06", maxPerDay: 1));
        OpenAccounts(5);
        _clock.Advance(TimeSpan.FromDays(1));

        (await RunAsync(Settings("2027-01-06", maxPerDay: 1))).Sent.Should().Be(1);
    }

    [Fact]
    public async Task AfterTheDeadline_NothingGoesOut_AndAWarningCountsWhoIsMissing()
    {
        OpenAccounts(3);
        IPolicyNoticeSettings settings = Settings("2027-01-06", maxPerDay: 2); // the last email leaves before 29 Dec, 23:00 UTC
        await RunAsync(settings);
        _clock.Advance(new DateTimeOffset(2026, 12, 29, 23, 0, 0, TimeSpan.Zero) - _clock.GetUtcNow());

        PolicyNoticeRun run = await RunAsync(settings);

        run.Outcome.Should().Be(PolicyNoticeRunOutcome.PastDeadline);
        _sentTo.Should().HaveCount(2);
        _logger.Messages(LogLevel.Warning).Should().ContainSingle().Which.Should().Contain("1 didn't go out");
    }

    [Fact]
    public async Task ASecondBeforeTheDeadline_ItStillGoesOut()
    {
        OpenAccounts(1);
        _clock.Advance(new DateTimeOffset(2026, 12, 28, 22, 59, 59, TimeSpan.Zero) - _clock.GetUtcNow());

        (await RunAsync(Settings("2027-01-05"))).Sent.Should().Be(1);
    }

    [Fact]
    public async Task ARunThatReachesTheDeadline_Stops()
    {
        OpenAccounts(3);
        _clock.Advance(new DateTimeOffset(2026, 12, 28, 22, 59, 0, TimeSpan.Zero) - _clock.GetUtcNow());
        _notifications.When(n => n.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()))
            .Do(_ => _clock.Advance(TimeSpan.FromMinutes(2)));

        PolicyNoticeRun run = await RunAsync(Settings("2027-01-05"));

        run.Should().Match<PolicyNoticeRun>(r => r.Sent == 1 && r.Waiting == 2);
    }

    // ---- the room ----

    [Theory]
    [InlineData(59, 60, 1)]
    [InlineData(60, 60, 0)]
    [InlineData(75, 60, 0)]
    [InlineData(75, 0, 2)] // a paid plan: no ceiling
    public async Task TheStudiosOwnEmail_ComesFirst(int studioEmails, int ceiling, int expected)
    {
        OpenAccounts(2);
        SeedStudioEmails(studioEmails, Start.UtcDateTime.Date);
        SeedStudioEmails(30, Start.UtcDateTime.Date.AddSeconds(-1)); // yesterday's don't count

        (await RunAsync(Settings(ceiling: ceiling))).Sent.Should().Be(expected);
    }

    [Fact]
    public async Task NoMoreThanTheDaysShare_AndTheNextDayGoesOn()
    {
        OpenAccounts(5);
        IPolicyNoticeSettings settings = Settings(maxPerDay: 2);

        (await RunAsync(settings)).Should().Be(new PolicyNoticeRun(PolicyNoticeRunOutcome.Ran, Sent: 2, Waiting: 3));
        _clock.Advance(TimeSpan.FromHours(1));
        (await RunAsync(settings)).Sent.Should().Be(0);
        _clock.Advance(TimeSpan.FromHours(13)); // 00:00 UTC
        (await RunAsync(settings)).Sent.Should().Be(2);
        _clock.Advance(TimeSpan.FromDays(1));
        (await RunAsync(settings)).Should().Match<PolicyNoticeRun>(r => r.Sent == 1 && r.Waiting == 0);
        _sentTo.Should().OnlyHaveUniqueItems().And.HaveCount(5);
    }

    [Fact]
    public async Task TheNoticesCountAsThePlatformsEmails()
    {
        OpenAccounts(3);
        IPolicyNoticeSettings settings = Settings(maxPerDay: 40, ceiling: 2);

        (await RunAsync(settings)).Sent.Should().Be(2);
        (await RunAsync(settings)).Sent.Should().Be(0);
    }

    // ---- failures ----

    [Fact]
    public async Task AFailedEmail_IsTriedThreeTimes_AnHourApart()
    {
        List<Guid> people = OpenAccounts(2);
        string address = AddressOf(people[0]);
        _refused.Add(address);

        (await RunAsync()).Should().Match<PolicyNoticeRun>(r => r.Sent == 1 && r.Failed == 1 && r.Waiting == 1);
        _clock.Advance(TimeSpan.FromMinutes(59));
        (await RunAsync()).Failed.Should().Be(0, "an hour hasn't passed");
        _clock.Advance(TimeSpan.FromMinutes(1));
        (await RunAsync()).Failed.Should().Be(1);
        _clock.Advance(TimeSpan.FromHours(1));
        (await RunAsync()).Should().Match<PolicyNoticeRun>(r => r.Failed == 1 && r.Waiting == 0);
        _clock.Advance(TimeSpan.FromHours(5));
        (await RunAsync()).Failed.Should().Be(0, "three times are enough");

        Of(people[0]).Should().BeEquivalentTo(new { EmailState = PolicyNoticeEmailState.Failed, Attempts = 3 });
    }

    [Fact]
    public async Task ASecondTryThatWorks_IsSent()
    {
        Guid person = OpenAccounts(1).Single();
        _refused.Add(AddressOf(person));
        await RunAsync();
        _refused.Clear();
        _clock.Advance(TimeSpan.FromHours(1));

        (await RunAsync()).Sent.Should().Be(1);

        Of(person).Should().BeEquivalentTo(new { EmailState = PolicyNoticeEmailState.Sent, Attempts = 2 });
    }

    [Theory]
    [InlineData(59, 0)]
    [InlineData(60, 1)]
    public async Task ARowLeftInSending_IsTriedAgainAfterAnHour(int minutesAgo, int expected)
    {
        Guid person = OpenAccounts(1).Single();
        PolicyNoticeReceipt left = PolicyNoticeReceipt.Create(PolicyNotices.Key, person, needsEmail: true, Start.UtcDateTime.AddDays(-1));
        left.StartSending(Start.UtcDateTime.AddMinutes(-minutesAgo));
        _db.PolicyNoticeReceipts.Add(left);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();

        (await RunAsync()).Sent.Should().Be(expected);
    }

    [Fact]
    public async Task AnEmailThatWentOut_ButCouldNotBeWrittenDown_GoesOutAgain()
    {
        Guid person = OpenAccounts(1).Single();
        _saves.FailWhen = db => db.ChangeTracker.Entries<PolicyNoticeReceipt>()
            .Any(e => e.State == EntityState.Modified && e.Entity.EmailState == PolicyNoticeEmailState.Sent);

        (await RunAsync()).Sent.Should().Be(1);
        Of(person).EmailState.Should().Be(PolicyNoticeEmailState.Sending);
        _clock.Advance(TimeSpan.FromHours(1));
        await RunAsync();

        _sentTo.Should().Equal(AddressOf(person), AddressOf(person));
        Of(person).EmailState.Should().Be(PolicyNoticeEmailState.Sent);
    }

    [Fact]
    public async Task WhenTheListCannotBeSaved_NothingIsSent_AndTheNextRunDoesIt()
    {
        OpenAccounts(2);
        _saves.FailWhen = _ => true;

        (await RunAsync()).Should().Be(new PolicyNoticeRun(PolicyNoticeRunOutcome.Ran));
        _sentTo.Should().BeEmpty();
        (await RunAsync()).Sent.Should().Be(2);
    }

    [Fact]
    public async Task AServerThatStops_LeavesTheEmailOnItsWayInSending_AndTheRestWaiting()
    {
        OpenAccounts(3);
        using CancellationTokenSource stop = new();
        int asked = 0;
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                if (++asked < 2) return Task.CompletedTask;
                stop.Cancel();
                return Task.FromCanceled(call.Arg<CancellationToken>());
            });

        PolicyNoticeRun run = await RunAsync(ct: stop.Token);

        run.Should().Match<PolicyNoticeRun>(r => r.Sent == 1 && r.Failed == 0 && r.Waiting == 2);
        _db.PolicyNoticeReceipts.AsNoTracking().Select(r => r.EmailState).ToList().Should().BeEquivalentTo(
            [PolicyNoticeEmailState.Sent, PolicyNoticeEmailState.Sending, PolicyNoticeEmailState.Pending]);
    }

    // ---- what is logged ----

    [Fact]
    public async Task TheLog_HasCounts_AndNeverAnAddress()
    {
        List<Guid> people = OpenAccounts(2);
        _refused.Add(AddressOf(people[0])); // its error message repeats the address

        await RunAsync();

        _logger.Entries.Should().HaveCount(2);
        _logger.Entries.Should().OnlyContain(e => !e.Message.Contains('@') && !e.Message.Contains("example.test"));
        _logger.Messages(LogLevel.Information).Single().Should().Contain("1 sent, 1 failed, 1 waiting, room for 39 more today");
    }
}
