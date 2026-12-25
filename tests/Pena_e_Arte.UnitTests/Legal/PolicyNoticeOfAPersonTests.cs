using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Legal;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Application.Legal.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Legal.PolicyNoticeTestData;

namespace Pena_e_Arte.UnitTests.Legal;

// PRIVACY-NOTICE §5.5: the notice in the app, until the person closes it or the change day comes.
public class PolicyNoticeOfAPersonTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly MutableTimeProvider _clock = new(new DateTimeOffset(2026, 12, 28, 10, 0, 0, TimeSpan.Zero));
    private readonly Guid _me = Guid.NewGuid();

    private static ICurrentUser User(Guid id)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        return user;
    }

    private Task<PolicyNoticeResponse?> ReadAsync(IPolicyNoticeSettings? settings = null, Guid? user = null) =>
        new GetPolicyNoticeHandler(_db, User(user ?? _me), settings ?? Settings(), _clock).Handle(new GetPolicyNoticeQuery(), default);

    private Task CloseAsync(IPolicyNoticeSettings? settings = null) =>
        new DismissPolicyNoticeHandler(_db, User(_me), settings ?? Settings(), _clock)
            .Handle(new DismissPolicyNoticeCommand(PolicyNotices.Key), default);

    [Fact]
    public async Task WhileItRuns_ThePersonSeesIt()
    {
        (await ReadAsync()).Should().Be(new PolicyNoticeResponse(
            PolicyNotices.Key, new DateOnly(2027, 1, 20), PolicyNotices.InApp(new DateOnly(2027, 1, 20))));
    }

    [Fact]
    public async Task WithoutADate_ThereIsNone_AndClosingWritesNothing()
    {
        (await ReadAsync(Settings(date: null, emails: false))).Should().BeNull();

        await CloseAsync(Settings(date: null, emails: false));

        _db.PolicyNoticeReceipts.Should().BeEmpty();
    }

    [Fact]
    public async Task TheEmailsNeedNotBeOn()
    {
        (await ReadAsync(Settings(emails: false))).Should().NotBeNull();
    }

    [Fact]
    public async Task OnTheChangeDay_ItIsGone_AtMidnightInTirana()
    {
        _clock.Advance(new DateTimeOffset(2027, 1, 19, 22, 59, 59, TimeSpan.Zero) - _clock.GetUtcNow());
        (await ReadAsync()).Should().NotBeNull();

        _clock.Advance(TimeSpan.FromSeconds(1));
        (await ReadAsync()).Should().BeNull();
    }

    [Fact]
    public async Task ClosedByOne_StaysOpenForAnother()
    {
        await CloseAsync();

        (await ReadAsync()).Should().BeNull();
        (await ReadAsync(user: Guid.NewGuid())).Should().NotBeNull();
    }

    [Fact]
    public async Task ClosedBeforeTheJobWroteTheRow_TheEmailStillGoesOut()
    {
        await CloseAsync();

        PolicyNoticeReceipt receipt = await _db.PolicyNoticeReceipts.SingleAsync();
        receipt.Should().BeEquivalentTo(new { UserId = _me, EmailState = PolicyNoticeEmailState.Pending, DismissedAt = _clock.GetUtcNow().UtcDateTime });
    }

    [Fact]
    public async Task ClosedAfterTheLastDayForEmails_NoneIsNeeded()
    {
        _clock.Advance(new DateTimeOffset(2027, 1, 12, 23, 0, 0, TimeSpan.Zero) - _clock.GetUtcNow());

        await CloseAsync();

        (await _db.PolicyNoticeReceipts.SingleAsync()).EmailState.Should().Be(PolicyNoticeEmailState.NotNeeded);
    }

    [Fact]
    public async Task ClosingTwice_KeepsTheFirstTime()
    {
        DateTime first = _clock.GetUtcNow().UtcDateTime;
        await CloseAsync();
        _clock.Advance(TimeSpan.FromDays(1));

        await CloseAsync();

        (await _db.PolicyNoticeReceipts.SingleAsync()).DismissedAt.Should().Be(first);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("privacy-something-else")]
    public void OnlyTheCurrentNotice_CanBeClosed(string? key)
    {
        new DismissPolicyNoticeValidator().Validate(new DismissPolicyNoticeCommand(key!)).IsValid.Should().BeFalse();
        new DismissPolicyNoticeValidator().Validate(new DismissPolicyNoticeCommand(PolicyNotices.Key)).IsValid.Should().BeTrue();
    }
}
