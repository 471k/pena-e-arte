using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>P18: one email at 15 dollars, one at 30, each once a month.</summary>
public class CheckSupportCostTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly FiguresInMemory _figures = new();
    private readonly INotificationService _mail = Substitute.For<INotificationService>();
    private DateTimeOffset _now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private Task CheckAsync() =>
        new CheckSupportCostHandler(_db, _figures, Settings(), _mail, new FixedTimeProvider(_now), NullLogger<CheckSupportCostHandler>.Instance)
            .Handle(new CheckSupportCostCommand(), default);

    private Task SpendAsync(decimal dollars) =>
        _figures.AddAsync(DateOnly.FromDateTime(_now.UtcDateTime), "owner", new SupportFigureChange { CostUsd = dollars }, default);

    private Task MailsAsync(int count) =>
        _mail.Received(count).SendEmailAsync(PlatformContacts.SupportEmail, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task BelowTheAlert_NothingHappens()
    {
        await SpendAsync(14.99m);
        await CheckAsync();
        await MailsAsync(0);
        _db.NotificationLogs.Should().BeEmpty();
    }

    [Fact]
    public async Task TheAlertThenThePause_EachOnce_AndAgainNextMonth()
    {
        await SpendAsync(15m);
        await CheckAsync();
        await CheckAsync();
        await MailsAsync(1);
        _db.NotificationLogs.Select(n => n.Kind).Should().Equal(CheckSupportCostHandler.AlertKind);

        await SpendAsync(15m);
        await CheckAsync();
        await CheckAsync();
        await MailsAsync(2);
        NotificationLog paused = _db.NotificationLogs.Single(n => n.Kind == CheckSupportCostHandler.PausedKind);
        paused.Body.Should().Contain("$30").And.Contain("December 2026");

        _now = _now.AddDays(8);
        await CheckAsync();
        await MailsAsync(2);
        await SpendAsync(16m);
        await CheckAsync();
        await MailsAsync(3);
    }

    [Fact]
    public async Task AFailedEmail_IsRecordedAsFailed_AndTheJobGoesOn()
    {
        _mail.SendEmailAsync(default!, default!, default!, default).ThrowsAsyncForAnyArgs(new InvalidOperationException("no mail today"));
        await SpendAsync(20m);
        await CheckAsync();
        _db.NotificationLogs.Should().ContainSingle().Which.IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void ACall_CostsWhatThePriceListSays_AndAModelWithoutAPriceIsNeverFree()
    {
        SupportTokens tokens = new(1_000_000, 1_000_000, 1_000_000, 1_000_000);
        Settings().CostOf(tokens).Should().Be(0.10m + 0.50m + 0.01m + 0.125m);
        Settings(model: "claude-sonnet-5-6").CostOf(tokens).Should().Be(2m + 10m + 0.10m + 2.50m);
        Settings(model: "something-new").CostOf(tokens).Should().Be(Settings(model: "claude-sonnet-5-6").CostOf(tokens));
    }
}
