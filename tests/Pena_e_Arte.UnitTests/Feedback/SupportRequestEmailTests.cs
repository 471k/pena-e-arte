using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Feedback;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Feedback;

/// <summary>A new support request reaches the TattooOS team by email: once, without the person's words or name, and never
/// at the price of the request itself.</summary>
public class SupportRequestEmailTests
{
    private const string BaseUrl = "https://app.example.test";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 15, 0, 0, TimeSpan.Zero);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly Guid _studioId = Guid.NewGuid();

    public SupportRequestEmailTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _user.UserId.Returns(Guid.NewGuid());
        _user.Role.Returns("client");
        _appSettings.BaseUrl.Returns(BaseUrl);
    }

    private SubmitFeedbackHandler CreateSut() => new(
        _db, _tenant, _user, FakeStorage.Create(), _notifications, _appSettings, new FixedTimeProvider(Now),
        NullLogger<SubmitFeedbackHandler>.Instance);

    [Fact]
    public async Task ASupportRequest_SendsOneEmailToTheTeam_WithTheReferenceTheRoleTheStudioAndTheInboxLink()
    {
        await SeedStudioAsync("Ink & Soul");

        MyFeedbackReportResponse result = await SubmitAsync("SupportRequest");

        string reference = SupportReference.For(result.Id);
        await _notifications.Received(1).SendEmailAsync(
            PlatformContacts.SupportEmail,
            $"New support request {reference}",
            Arg.Is<string>(b => b.Contains(reference) && b.Contains("client") && b.Contains("Ink &amp; Soul")
                                && b.Contains($"{BaseUrl}/platform/feedback")),
            Arg.Any<CancellationToken>());
        _notifications.ReceivedCalls().Should().ContainSingle();
        _db.FeedbackReports.Single().SupportEmailedAt.Should().Be(Now.UtcDateTime);
    }

    [Fact]
    public async Task TheEmail_CarriesNothingThePersonWrote()
    {
        await SeedStudioAsync("Studio");
        string subject = "", body = "";
        await _notifications.SendEmailAsync(
            Arg.Any<string>(), Arg.Do<string>(s => subject = s), Arg.Do<string>(b => body = b), Arg.Any<CancellationToken>());

        await SubmitAsync("SupportRequest");

        body.Should().NotBeEmpty();
        (subject + body).Should().NotContain("Zamira").And.NotContain("allergic");
    }

    [Theory]
    [InlineData("BugReport")]
    [InlineData("FeatureRequest")]
    [InlineData("General")]
    public async Task OtherFeedback_SendsNoEmail(string type)
    {
        await SeedStudioAsync("Studio");
        _user.Role.Returns("owner");

        await SubmitAsync(type);

        _notifications.ReceivedCalls().Should().BeEmpty();
        _db.FeedbackReports.Single().SupportEmailedAt.Should().BeNull();
    }

    [Fact]
    public async Task AFailedEmail_KeepsTheRequest_AndLeavesNoTimeBehind()
    {
        await SeedStudioAsync("Studio");
        _notifications.SendEmailAsync(
                Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("mail is down"));

        MyFeedbackReportResponse result = await SubmitAsync("SupportRequest");

        FeedbackReport saved = _db.FeedbackReports.Single(r => r.Id == result.Id);
        saved.SupportEmailedAt.Should().BeNull("the next message may then send one straight away");
    }

    [Fact]
    public async Task ClosingThePageWhileItSends_DoesNotCancelTheEmail()
    {
        await SeedStudioAsync("Studio");
        using CancellationTokenSource request = new();

        await CreateSut().Handle(Command("SupportRequest"), request.Token);

        await _notifications.Received(1).SendEmailAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), CancellationToken.None);
    }

    [Fact]
    public void TheReplyToTheRequester_NamesTheReference_AndLinksToTheApp()
    {
        Guid id = Guid.Parse("1a2b3c4d-0000-0000-0000-000000000000");

        SupportRequestEmail email = SupportRequestEmails.ReplyToRequester(id, BaseUrl);

        email.Subject.Should().Be("You have a reply to your support request SR-1A2B3C4D");
        email.Body.Should().Contain($"href=\"{BaseUrl}/?chat=request\"").And.Contain("open your request");
    }

    [Fact]
    public void AStudioNameWithMarkup_ReachesTheEmailAsText()
    {
        SupportRequestEmail email = SupportRequestEmails.ReplyToTeam(
            Guid.NewGuid(), "owner", "<img src=x onerror=alert(1)>", BaseUrl);

        email.Body.Should().NotContain("<img").And.Contain("&lt;img");
    }

    private Task<MyFeedbackReportResponse> SubmitAsync(string type) => CreateSut().Handle(Command(type), default);

    private static SubmitFeedbackCommand Command(string type) => new(new SubmitFeedbackRequest(
        type, "Question from Zamira", "I am allergic to red ink, who can I ask about it?"));

    private async Task SeedStudioAsync(string name)
    {
        _db.Studios.Add(new Studio { Id = _studioId, Name = name, Slug = "studio", IsActive = true });
        await _db.SaveChangesAsync();
    }
}
