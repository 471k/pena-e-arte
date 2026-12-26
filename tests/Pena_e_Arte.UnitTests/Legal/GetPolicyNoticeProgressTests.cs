using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Legal.PolicyNoticeTestData;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.7: the admin's five states. The page only repeats what the job does.
public class GetPolicyNoticeProgressTests
{
    private static readonly DateTime Now = new(2026, 12, 28, 10, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly List<Guid> _open = [];

    private async Task<PolicyNoticeProgressResponse> AskAsync(IPolicyNoticeSettings settings, DateTime? now = null)
    {
        IIdentityService identity = Substitute.For<IIdentityService>();
        identity.GetOpenAccountIdsAsync(Arg.Any<CancellationToken>()).Returns(_open);
        return await new GetPolicyNoticeProgressHandler(_db, identity, settings, new FixedTimeProvider(now ?? Now))
            .Handle(new GetPolicyNoticeProgressQuery(), default);
    }

    /// <summary>A person whose email stands as <paramref name="move"/> leaves it.</summary>
    private void Person(Action<PolicyNoticeReceipt>? move = null, bool isOpen = true, bool needsEmail = true, string key = PolicyNotices.Key)
    {
        Guid id = Guid.NewGuid();
        if (isOpen) _open.Add(id);
        PolicyNoticeReceipt receipt = PolicyNoticeReceipt.Create(key, id, needsEmail, Now.AddDays(-1));
        move?.Invoke(receipt);
        _db.PolicyNoticeReceipts.Add(receipt);
        _db.SaveChanges();
    }

    private static Action<PolicyNoticeReceipt> SentAt(DateTime at) => r => { r.StartSending(at); r.MarkSent(at); };
    private static void FailedOnce(PolicyNoticeReceipt r) { r.StartSending(Now); r.MarkFailed(Now); }

    [Fact]
    public async Task Off_StillSaysHowManyAccountsThereAre_AndTheEarliestDate()
    {
        _open.AddRange(Enumerable.Range(0, 41).Select(_ => Guid.NewGuid()));

        PolicyNoticeProgressResponse answer = await AskAsync(Settings(date: null, emails: false));

        answer.Should().Be(new PolicyNoticeProgressResponse(
            PolicyNotices.Key, null, null, EmailsEnabled: false, OpenAccounts: 41, Sent: 0, Waiting: 0, Failed: 0, GivenUp: 0, NotNeeded: 0,
            Dismissed: 0, null, null, MaxEmailsPerDay: 40,
            EarliestEffectiveDate: new DateOnly(2027, 1, 7), // 29 December is the first day, two days of sending, then seven
            State: "Off"));
    }

    [Fact]
    public async Task ADateWithoutEmails_IsOff_UntilOneWentOut()
    {
        Person();
        (await AskAsync(Settings(emails: false))).State.Should().Be("Off");

        Person(SentAt(Now));
        (await AskAsync(Settings(emails: false))).State.Should().Be("Sending", "switched off half way, the figures still matter");
    }

    [Fact]
    public async Task TooLate_WhenTheDaysLeftDoNotReachEveryone_OrTheDeadlineIsOver()
    {
        Person();
        Person();

        (await AskAsync(Settings("2027-01-05", maxPerDay: 1))).State.Should().Be("TooLate");
        (await AskAsync(Settings("2027-01-06", maxPerDay: 1))).State.Should().Be("Sending");
        (await AskAsync(Settings("2027-01-06", maxPerDay: 1), new DateTime(2026, 12, 29, 23, 0, 0, DateTimeKind.Utc)))
            .State.Should().Be("TooLate");
    }

    [Fact]
    public async Task Sending_CountsEveryone_AndAccountsTheJobHasNotSeenYet()
    {
        Person(SentAt(Now.AddHours(-3)));
        Person(SentAt(Now.AddHours(-1)));
        Person(r => r.Dismiss(Now));
        Person(r => r.StartSending(Now));
        Person(FailedOnce);
        Person(needsEmail: false, isOpen: false);
        Person(isOpen: false); // closed since: nobody waits for it
        Person(SentAt(Now), key: "privacy-an-older-one", isOpen: false);
        _open.Add(Guid.NewGuid()); // registered a minute ago

        PolicyNoticeProgressResponse answer = await AskAsync(Settings());

        answer.Should().Be(new PolicyNoticeProgressResponse(
            PolicyNotices.Key, new DateOnly(2027, 1, 20), new DateTime(2027, 1, 12, 23, 0, 0, DateTimeKind.Utc), EmailsEnabled: true,
            OpenAccounts: 6, Sent: 2, Waiting: 3, Failed: 1, GivenUp: 0, NotNeeded: 1, Dismissed: 1, Now.AddHours(-3), Now.AddHours(-1),
            MaxEmailsPerDay: 40, EarliestEffectiveDate: new DateOnly(2027, 1, 6), State: "Sending"));
    }

    // NOTICE-SEND-AGAIN: only what the button can help with.
    [Fact]
    public async Task GivenUp_CountsOpenAccountsWithoutATryLeft()
    {
        static void ThreeTries(PolicyNoticeReceipt r, DateTime at) { for (int i = 0; i < 3; i++) r.StartSending(at); }
        Person(r => { ThreeTries(r, Now.AddHours(-2)); r.MarkFailed(Now.AddHours(-2)); });
        Person(r => ThreeTries(r, Now.AddHours(-1)));                                       // stuck, an hour ago
        Person(r => { ThreeTries(r, Now.AddMinutes(-59)); r.MarkFailed(Now); });            // may still be running
        Person(FailedOnce);                                                                 // the job tries it again
        Person(r => { ThreeTries(r, Now.AddHours(-2)); r.MarkFailed(Now.AddHours(-2)); }, isOpen: false);

        PolicyNoticeProgressResponse answer = await AskAsync(Settings());

        answer.Should().Match<PolicyNoticeProgressResponse>(a => a.GivenUp == 2 && a.Failed == 3 && a.Waiting == 1);
    }

    [Fact]
    public async Task AllSent_OnceNobodyWaits()
    {
        Person(SentAt(Now));
        Person(needsEmail: false, isOpen: false);

        (await AskAsync(Settings())).State.Should().Be("AllSent");
    }

    [Fact]
    public async Task AfterTheDeadline_SomebodyWithoutTheEmail_MakesItIncomplete_ButANewAccountDoesNot()
    {
        DateTime after = new(2027, 1, 12, 23, 0, 0, DateTimeKind.Utc);
        Person(SentAt(Now));
        _open.Add(Guid.NewGuid());
        (await AskAsync(Settings(), after)).State.Should().Be("AllSent");

        Person(FailedOnce);
        Person();
        PolicyNoticeProgressResponse answer = await AskAsync(Settings(), after);

        answer.Should().Match<PolicyNoticeProgressResponse>(a => a.State == "Incomplete" && a.Failed == 1 && a.Waiting == 1);
    }
}
