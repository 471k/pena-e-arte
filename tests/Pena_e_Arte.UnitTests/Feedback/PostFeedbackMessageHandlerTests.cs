using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Feedback;

public class PostFeedbackMessageHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly Guid _ownerUserId = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();

    private PostFeedbackMessageHandler CreateSut() => new(_db, _user, _tenant, _realtime, _jobs);

    private FeedbackReport SeedReport(FeedbackStatus status = FeedbackStatus.Open)
    {
        FeedbackReport report = FeedbackReport.Create(
            _studioId, _ownerUserId, "owner", "Ink Soul", FeedbackType.SupportRequest, "Title", "Body of the ticket.");
        if (status != FeedbackStatus.Open) report.UpdateStatus(status, null);
        _db.FeedbackReports.Add(report);
        return report;
    }

    [Fact]
    public async Task Handle_TicketOwner_CreatesMessage()
    {
        FeedbackReport report = SeedReport();
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        FeedbackMessageResponse result = await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Any update?")), default);

        result.Body.Should().Be("Any update?");
        _db.FeedbackMessages.Should().ContainSingle();
    }

    [Fact]
    public async Task Handle_TicketOwner_PushesSignalREventToTicketGroup()
    {
        FeedbackReport report = SeedReport();
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Any update?")), default);

        await _realtime.Received(1).NotifyTicketAsync(
            report.Id, "SupportMessageReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_DifferentUser_ThrowsNotFound()
    {
        FeedbackReport report = SeedReport();
        await _db.SaveChangesAsync();
        _user.UserId.Returns(Guid.NewGuid());
        _user.Role.Returns("artist");
        _tenant.StudioId.Returns(_studioId);

        Func<Task> act = () => CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Sneaky")), default);

        await act.Should().ThrowAsync<NotFoundException>();
        _db.FeedbackMessages.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_UnknownReportId_ThrowsNotFound()
    {
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        Func<Task> act = () => CreateSut().Handle(
            new PostFeedbackMessageCommand(Guid.NewGuid(), new PostFeedbackMessageRequest("Hi")), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_StudioSideReplyOnResolvedTicket_ReopensIt()
    {
        FeedbackReport report = SeedReport(FeedbackStatus.Resolved);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Still broken")), default);

        report.Status.Should().Be(FeedbackStatus.Open);
        report.ResolvedAt.Should().BeNull();
    }

    [Fact]
    public async Task Handle_StudioSideReplyOnDismissedTicket_ReopensIt()
    {
        FeedbackReport report = SeedReport(FeedbackStatus.Dismissed);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Please reconsider")), default);

        report.Status.Should().Be(FeedbackStatus.Open);
    }

    // SUPPORT-ASSISTANT 17.1: the studio's owner reads these too, and is the one closing them.
    [Fact]
    public async Task Handle_StudioOwnersAnswerOnAClosedRequest_DoesNotReopenIt_AndTheSendersDoes()
    {
        Guid client = Guid.NewGuid();
        FeedbackReport report = FeedbackReport.CreateFromAssistant(
            client, "client", _studioId, "Ink Soul", "Where do I park?", SupportCategory.Studio, SupportRoute.StudioOwner, false, null);
        report.UpdateStatus(FeedbackStatus.Resolved, null);
        _db.FeedbackReports.Add(report);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        await CreateSut().Handle(new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Behind the shop.")), default);
        report.Status.Should().Be(FeedbackStatus.Resolved);

        _user.UserId.Returns(client);
        _user.Role.Returns("client");
        await CreateSut().Handle(new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("It was full.")), default);
        report.Status.Should().Be(FeedbackStatus.Open);
    }

    [Fact]
    public async Task Handle_AdminReplyOnResolvedTicket_DoesNotReopenIt()
    {
        FeedbackReport report = SeedReport(FeedbackStatus.Resolved);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(Guid.NewGuid());
        _user.Role.Returns("admin");
        _tenant.StudioId.Returns(Guid.NewGuid());

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Closing this out")), default);

        report.Status.Should().Be(FeedbackStatus.Resolved);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task Handle_ReplyOnASupportRequest_QueuesTheEmailForExactlyThatMessage(string role)
    {
        FeedbackReport report = SeedReport();
        await _db.SaveChangesAsync();
        _user.UserId.Returns(role == "admin" ? Guid.NewGuid() : _ownerUserId);
        _user.Role.Returns(role);
        _tenant.StudioId.Returns(_studioId);

        FeedbackMessageResponse result = await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("A reply")), default);

        _jobs.Received(1).EnqueueSupportReplyEmail(result.Id);
    }

    [Fact]
    public async Task Handle_ReplyOnABugReport_QueuesNoEmail()
    {
        FeedbackReport report = FeedbackReport.Create(
            _studioId, _ownerUserId, "owner", "Ink Soul", FeedbackType.BugReport, "Title", "Body of the bug report.");
        _db.FeedbackReports.Add(report);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(Guid.NewGuid());
        _user.Role.Returns("admin");

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Thanks, fixed")), default);

        _jobs.DidNotReceive().EnqueueSupportReplyEmail(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Handle_ReplyOnOpenTicket_DoesNotChangeStatus()
    {
        FeedbackReport report = SeedReport(FeedbackStatus.Open);
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_ownerUserId);
        _user.Role.Returns("owner");
        _tenant.StudioId.Returns(_studioId);

        await CreateSut().Handle(
            new PostFeedbackMessageCommand(report.Id, new PostFeedbackMessageRequest("Following up")), default);

        report.Status.Should().Be(FeedbackStatus.Open);
    }
}
