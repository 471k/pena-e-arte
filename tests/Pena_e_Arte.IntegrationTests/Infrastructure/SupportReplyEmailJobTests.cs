using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>The email about a reply on a support request, against real MySQL: who gets it, at most one in ten minutes for
/// each direction, and no reply that nobody hears about.</summary>
[Collection("Database")]
public class SupportReplyEmailJobTests(DatabaseFixture fixture)
{
    private const string RequesterAddress = "requester@example.test";
    private static readonly DateTime Start = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly ListLogger<SupportReplyEmailJob> _log = new();
    private readonly TestClock _clock = new(Start);
    private readonly Guid _requesterId = Guid.NewGuid();

    [Fact]
    public async Task ReplyFromTheTeam_EmailsTheRequester_WithoutTheText()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "admin", minutes: 1);

        await RunAsync(reply, atMinute: 1);

        string reference = SupportReference.For(requestId);
        await _notifications.Received(1).SendEmailAsync(
            RequesterAddress, $"You have a reply to your support request {reference}",
            Arg.Is<string>(b => b.Contains("https://app.example.test") && !b.Contains("secret words")),
            Arg.Any<CancellationToken>());
        _notifications.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task ReplyFromTheRequester_EmailsTheTeam_WithoutTheText()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "owner", minutes: 20);

        await RunAsync(reply, atMinute: 20);

        await _notifications.Received(1).SendEmailAsync(
            PlatformContacts.SupportEmail, $"New reply on support request {SupportReference.For(requestId)}",
            Arg.Is<string>(b => b.Contains("/platform/feedback") && !b.Contains("secret words")),
            Arg.Any<CancellationToken>());
    }

    // SUPPORT-ASSISTANT 17.1: a request the studio's owner reads.
    [Theory]
    [InlineData("owner@example.test", "owner@example.test", "/support-requests")]
    [InlineData("", PlatformContacts.SupportEmail, "/platform/feedback")]
    public async Task ReplyFromTheRequester_OnAStudiosRequest_EmailsItsOwner(string ownerAddress, string expected, string path)
    {
        Guid studioId = Guid.NewGuid();
        await using (AppDbContext db = fixture.CreateDbContext(studioId))
        {
            db.Studios.Add(new Studio { Id = studioId, Name = "Ink", Slug = studioId.ToString("N")[..8], CountryCode = "PT", Currency = "EUR", OwnerEmail = ownerAddress });
            await db.SaveChangesAsync();
        }
        Guid requestId = await SeedAsync(FeedbackReport.CreateFromAssistant(
            _requesterId, "client", studioId, "Ink", "Can you move me to Friday?", SupportCategory.Studio, SupportRoute.StudioOwner, false, null));

        await RunAsync(await WriteAsync(requestId, "client", minutes: 20), atMinute: 20);

        await _notifications.Received(1).SendEmailAsync(
            expected, $"New reply on support request {SupportReference.For(requestId)}",
            Arg.Is<string>(b => b.Contains(path) && !b.Contains("secret words")), Arg.Any<CancellationToken>());
        _notifications.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task ReplyFromTheStudiosOwner_EmailsTheRequester()
    {
        Guid requestId = await SeedAsync(FeedbackReport.CreateFromAssistant(
            _requesterId, "client", Guid.NewGuid(), "Ink", "Can you move me to Friday?", SupportCategory.Studio, SupportRoute.StudioOwner, false, null));

        await RunAsync(await WriteAsync(requestId, "owner", minutes: 1, author: Guid.NewGuid()), atMinute: 1);

        await _notifications.Received(1).SendEmailAsync(
            RequesterAddress, Arg.Any<string>(), Arg.Is<string>(b => !b.Contains("secret words")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EveryAnswerToAVisitor_IsEmailedAtOnce_WithItsTextAndHowToWriteBack()
    {
        Guid requestId = await SeedAsync(FeedbackReport.CreateFromGuest("visitor@example.test", "How do I sign up my studio?", null));
        Guid first = await WriteAsync(requestId, "admin", minutes: 1, text: "Open <b>Register</b>.\nThen follow the steps.");
        Guid second = await WriteAsync(requestId, "admin", minutes: 2, text: "One more thing.");

        await RunAsync(first, atMinute: 2);
        await RunAsync(second, atMinute: 2);

        string reference = SupportReference.For(requestId);
        await _notifications.Received(1).SendEmailAsync(
            "visitor@example.test", $"An answer to your request {reference}",
            Arg.Is<string>(b => b.Contains("Open &lt;b&gt;Register&lt;/b&gt;.<br>Then follow the steps.")
                && b.Contains($"To answer, write to us again and mention this number: {reference}")),
            Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendEmailAsync(
            "visitor@example.test", Arg.Any<string>(), Arg.Is<string>(b => b.Contains("One more thing.")), Arg.Any<CancellationToken>());
        _log.Entries.Should().OnlyContain(e => !e.Message.Contains("visitor@") && !e.Message.Contains("Register"));
        _jobs.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AReplyRightAfterTheRequest_WaitsForTheEndOfTheTenMinutes_AndIsThenSent()
    {
        // The email about the request itself went out at minute 0 (SubmitFeedbackHandler).
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "owner", minutes: 2);

        await RunAsync(reply, atMinute: 2);

        _notifications.ReceivedCalls().Should().BeEmpty();
        _jobs.Received(1).ScheduleSupportReplyEmail(reply, new DateTimeOffset(Start.AddMinutes(10)));

        await RunAsync(reply, atMinute: 10);

        _notifications.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task ThreeRepliesInTenMinutes_MakeTwoEmails_AndTheLastOneCoversTheThird()
    {
        Guid requestId = await SeedRequestAsync();
        Guid first = await WriteAsync(requestId, "admin", minutes: 1);
        await RunAsync(first, atMinute: 1);
        Guid second = await WriteAsync(requestId, "admin", minutes: 3);
        await RunAsync(second, atMinute: 3);
        Guid third = await WriteAsync(requestId, "admin", minutes: 4);
        await RunAsync(third, atMinute: 4);
        _notifications.ReceivedCalls().Should().ContainSingle("the second and third wait");

        await RunAsync(second, atMinute: 11);
        await RunAsync(third, atMinute: 11);

        _notifications.ReceivedCalls().Should().HaveCount(2);
        _log.Entries.Last().Message.Should().Contain("covers it");
    }

    [Fact]
    public async Task TheTwoDirections_DoNotHoldEachOtherBack()
    {
        Guid requestId = await SeedRequestAsync();
        Guid fromTeam = await WriteAsync(requestId, "admin", minutes: 11);
        await RunAsync(fromTeam, atMinute: 11);
        Guid fromRequester = await WriteAsync(requestId, "owner", minutes: 12);

        await RunAsync(fromRequester, atMinute: 12);

        _notifications.ReceivedCalls().Should().HaveCount(2);
    }

    [Fact]
    public async Task AWaitingReplyTheOtherSideAlreadyAnswered_SendsNothing()
    {
        Guid requestId = await SeedRequestAsync();
        Guid question = await WriteAsync(requestId, "owner", minutes: 2);
        await RunAsync(question, atMinute: 2);
        await WriteAsync(requestId, "admin", minutes: 5);

        await RunAsync(question, atMinute: 10);

        _notifications.ReceivedCalls().Should().BeEmpty();
        _log.Entries.Last().Message.Should().Contain("already answered");
    }

    [Fact]
    public async Task AFailedSend_ThrowsForHangfire_AndTheNextTrySends()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "admin", minutes: 1);
        _notifications.SendEmailAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new HttpRequestException("mail is down"), _ => Task.CompletedTask);

        Func<Task> firstTry = () => RunAsync(reply, atMinute: 1);
        await firstTry.Should().ThrowAsync<HttpRequestException>();
        (await RequestAsync(requestId)).RequesterEmailedAt.Should().BeNull();

        await RunAsync(reply, atMinute: 2);

        (await RequestAsync(requestId)).RequesterEmailedAt.Should().Be(Start.AddMinutes(2));
    }

    [Fact]
    public async Task TwoWorkersAtOnce_SendOneEmail()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "admin", minutes: 1);

        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => RunAsync(reply, atMinute: 1)));

        _notifications.ReceivedCalls().Should().ContainSingle();
    }

    [Fact]
    public async Task ARequesterWithoutAnAddress_OrAnUnknownMessage_SendsNothing()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "admin", minutes: 1);
        _identity.GetUserEmailAsync(_requesterId, Arg.Any<CancellationToken>()).Returns((string?)null);

        await RunAsync(reply, atMinute: 1, addressKnown: false);
        await RunAsync(Guid.NewGuid(), atMinute: 1);

        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task TheLog_NamesIdsAndTheOutcome_Only()
    {
        Guid requestId = await SeedRequestAsync();
        Guid reply = await WriteAsync(requestId, "admin", minutes: 1);

        await RunAsync(reply, atMinute: 1);

        ListLogger<SupportReplyEmailJob>.Entry entry = _log.Entries.Should().ContainSingle().Subject;
        entry.Level.Should().Be(LogLevel.Information);
        entry.Message.Should().Be($"SupportReplyEmailJob {reply}: email sent to the requester");
    }

    private async Task RunAsync(Guid messageId, int atMinute, bool addressKnown = true)
    {
        if (addressKnown)
            _identity.GetUserEmailAsync(_requesterId, Arg.Any<CancellationToken>()).Returns(RequesterAddress);
        _appSettings.BaseUrl.Returns("https://app.example.test");
        _clock.UtcNow = Start.AddMinutes(atMinute);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new SupportReplyEmailJob(db, _notifications, _identity, _appSettings, _jobs, _clock, _log).SendAsync(messageId);
    }

    private async Task<FeedbackReport> RequestAsync(Guid id)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.FeedbackReports.AsNoTracking().SingleAsync(r => r.Id == id);
    }

    private Task<Guid> SeedRequestAsync() => SeedAsync(FeedbackReport.Create(
        Guid.NewGuid(), _requesterId, "owner", "Studio", FeedbackType.SupportRequest, "secret words", "secret words here"));

    private async Task<Guid> SeedAsync(FeedbackReport report)
    {
        report.SetSupportEmailedAt(Start);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.FeedbackReports.Add(report);
        await db.SaveChangesAsync();
        return report.Id;
    }

    private async Task<Guid> WriteAsync(
        Guid requestId, string role, int minutes, Guid? author = null, string text = "secret words in a reply")
    {
        FeedbackMessage message = FeedbackMessage.Create(
            requestId, author ?? (role == "admin" ? Guid.NewGuid() : _requesterId), role, text);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.FeedbackMessages.Add(message);
        db.Entry(message).Property(m => m.CreatedAt).CurrentValue = Start.AddMinutes(minutes);
        await db.SaveChangesAsync();
        return message.Id;
    }
}
