using System.Text.Json;
using FluentAssertions;
using FluentValidation.Results;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Application.SupportAssistant.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.Feedback;

/// <summary>SUPPORT-ASSISTANT 17.2: the owner's two choices, assigning, and reading a chat. What the database does with the
/// lists and the figures: SupportToolsIntegrationTests.</summary>
public class SupportToolsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    private const string Reason = "They say the answer was wrong.";
    private const string ChatText = "my private words";
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly Guid _admin = Guid.NewGuid();
    private readonly Guid _studio = Guid.NewGuid();

    public SupportToolsTests() => _identity.GetUserIdsInRoleAsync("admin", Arg.Any<CancellationToken>()).Returns([_admin]);

    // ── The owner ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task TheOwner_ClosesARequest_AndTheAdminsNoteStays()
    {
        FeedbackReport request = await RequestAsync(SupportRoute.StudioOwner);
        request.UpdateStatus(FeedbackStatus.Open, "internal note");
        await _db.SaveChangesAsync();

        await SetStatusAsync(request.Id, "Resolved", _studio);

        (request.Status, request.AdminNote).Should().Be((FeedbackStatus.Resolved, "internal note"));
        request.ResolvedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ARequestThatWasntSentToTheirStudio_IsNotFound()
    {
        FeedbackReport toTheTeam = await RequestAsync(SupportRoute.PlatformAdmin);
        FeedbackReport theirs = await RequestAsync(SupportRoute.StudioOwner);
        FeedbackReport bug = FeedbackReport.Create(_studio, Guid.NewGuid(), "artist", "Ink Soul", FeedbackType.BugReport, "Bug", "Something is broken.");
        _db.FeedbackReports.Add(bug);
        await _db.SaveChangesAsync();

        foreach ((Guid id, Guid studio) in new[] { (toTheTeam.Id, _studio), (bug.Id, _studio), (theirs.Id, Guid.NewGuid()), (theirs.Id, Guid.Empty) })
            await FluentActions.Awaiting(() => SetStatusAsync(id, "Resolved", studio)).Should().ThrowAsync<NotFoundException>();

        (await _db.FeedbackReports.ToListAsync()).Should().OnlyContain(r => r.Status == FeedbackStatus.Open);
    }

    [Theory]
    [InlineData("Reviewing", true)]
    [InlineData("Resolved", true)]
    [InlineData("Open", false)]
    [InlineData("Dismissed", false)]
    [InlineData("2", false)]
    [InlineData("", false)]
    public void TheOwnerHasTwoStatuses(string status, bool valid) =>
        new UpdateStudioSupportRequestStatusValidator().Validate(new UpdateStudioSupportRequestStatusCommand(Guid.NewGuid(), status))
            .IsValid.Should().Be(valid);

    [Fact]
    public void TheOwnersList_ChecksItsFilters()
    {
        GetStudioSupportRequestsValidator validator = new();
        validator.Validate(new GetStudioSupportRequestsQuery("Dismissed", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1))).IsValid.Should().BeTrue();
        validator.Validate(new GetStudioSupportRequestsQuery()).IsValid.Should().BeTrue();
        ErrorsOf(validator.Validate(new GetStudioSupportRequestsQuery("0", new DateOnly(2026, 12, 2), new DateOnly(2026, 12, 1), 0, 101)))
            .Should().BeEquivalentTo("Status", "To", "Page", "PageSize");
    }

    // ── The admin ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task ARequest_IsAssignedToAnAdmin_AndToNobodyAgain()
    {
        FeedbackReport request = await RequestAsync();

        AssignFeedbackCommand assign = new(request.Id, _admin);
        await ThroughAuditAsync(assign, () => new AssignFeedbackHandler(_db, _identity).Handle(assign, default));
        request.AssignedToUserId.Should().Be(_admin);
        AuditLogEntry entry = await _db.AuditLogEntries.SingleAsync();
        (entry.Action, entry.TargetId, entry.StudioId).Should().Be((AuditActions.FeedbackAssigned, request.Id, _studio));
        entry.Metadata.Should().Be($"{{\"assignedTo\":\"{_admin}\"}}");

        await new AssignFeedbackHandler(_db, _identity).Handle(new AssignFeedbackCommand(request.Id, null), default);
        request.AssignedToUserId.Should().BeNull();
    }

    [Fact]
    public async Task SomeoneWhoIsNoAdmin_CantBeAssigned()
    {
        FeedbackReport request = await RequestAsync();
        await FluentActions.Awaiting(() => new AssignFeedbackHandler(_db, _identity).Handle(new AssignFeedbackCommand(request.Id, Guid.NewGuid()), default))
            .Should().ThrowAsync<NotFoundException>();
        request.AssignedToUserId.Should().BeNull();
        new AssignFeedbackValidator().Validate(new AssignFeedbackCommand(request.Id, Guid.Empty)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task TheAdmins_AreListedByName_OrByAddressWithoutOne()
    {
        Guid nameless = Guid.NewGuid();
        _identity.GetUserIdsInRoleAsync("admin", Arg.Any<CancellationToken>()).Returns([_admin, nameless]);
        _identity.GetAccountGivenNamesAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, string?> { [_admin] = "Zana", [nameless] = null });
        _identity.GetUserEmailAsync(nameless, Arg.Any<CancellationToken>()).Returns("admin@example.test");

        List<PlatformAdminResponse> admins = await new GetPlatformAdminsHandler(_identity).Handle(new GetPlatformAdminsQuery(), default);

        admins.Should().Equal(new PlatformAdminResponse(nameless, "admin@example.test"), new PlatformAdminResponse(_admin, "Zana"));
    }

    [Fact]
    public async Task ReadingAChat_LeavesItsTraceFirst_AndTheReasonStaysOutOfTheAuditLog()
    {
        FeedbackReport request = await RequestAsync(chat: await ChatAsync());

        ReadSupportChatCommand command = new(request.Id, $"  {Reason} ");
        SupportChatTextResponse text = await ThroughAuditAsync(command, () => ReadAsync(command));

        text.Lines.Should().Equal(
            new SupportChatLine(Now.UtcDateTime, true, ChatText, HasPicture: false),
            new SupportChatLine(Now.UtcDateTime, false, "I'm sorry you're dealing with that.", HasPicture: false));
        SupportAdminAccessLog trace = await _db.SupportAdminAccessLogs.SingleAsync();
        (trace.FeedbackReportId, trace.AdminUserId, trace.Reason, trace.ReadAt).Should().Be((request.Id, _admin, Reason, Now.UtcDateTime));
        AuditLogEntry entry = await _db.AuditLogEntries.SingleAsync();
        (entry.Action, entry.StudioId, entry.Metadata).Should().Be((AuditActions.SupportChatRead, _studio, "{}"));
    }

    [Fact]
    public async Task AChatThatIsGone_AndARequestWithoutOne_AreNotFound_AndNothingIsWrittenDown()
    {
        Guid expired = await ChatAsync(Now.UtcDateTime.AddDays(-7));
        foreach (FeedbackReport request in new[] { await RequestAsync(chat: expired), await RequestAsync(chat: Guid.NewGuid()), await RequestAsync() })
        {
            await FluentActions.Awaiting(() => ReadAsync(new ReadSupportChatCommand(request.Id, Reason))).Should().ThrowAsync<NotFoundException>();
            await FluentActions.Awaiting(() => FiguresAsync(request.Id)).Should().ThrowAsync<NotFoundException>();
        }
        (await _db.SupportAdminAccessLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task TheFiguresOfAChat_HaveNoWordOfIt_AndDontSayWhatKindASeriousMessageWas()
    {
        FeedbackReport request = await RequestAsync(chat: await ChatAsync());

        SupportChatFiguresResponse figures = await FiguresAsync(request.Id);

        SupportChatAnswerFigures answer = figures.Answers.Should().ContainSingle().Subject;
        (answer.Outcome, answer.InputTokens, answer.OutputTokens, answer.LatencyMs, answer.Helpful).Should().Be((SupportOutcomes.Escalated, 10, 20, 30, false));
        figures.DeletedAt.Should().Be(Now.UtcDateTime.AddDays(7));
        JsonSerializer.Serialize(figures).Should().NotContain(ChatText).And.NotContain("sorry").And.NotContainEquivalentOf("harassment");
        (await _db.SupportAdminAccessLogs.CountAsync()).Should().Be(0, "figures are free to read (D11)");
    }

    [Theory]
    [InlineData("too short", false)]
    [InlineData("   nine cha   ", false)]
    [InlineData("ten chars!", true)]
    [InlineData(null, false)]
    public void TheReason_HasAtLeastTenCharacters(string? reason, bool valid) =>
        new ReadSupportChatValidator().Validate(new ReadSupportChatCommand(Guid.NewGuid(), reason!)).IsValid.Should().Be(valid);

    [Fact]
    public void TheReason_HasAnEnd_AndEachRuleItsOwnWords()
    {
        ValidationResult result = new ReadSupportChatValidator().Validate(new ReadSupportChatCommand(Guid.NewGuid(), new string('a', 501)));
        result.Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("At most 500 characters.");
    }

    [Fact]
    public void TheInboxAndTheFigures_CheckTheirFilters()
    {
        GetFeedbackReportsValidator inbox = new();
        inbox.Validate(new GetFeedbackReportsQuery()).IsValid.Should().BeTrue();
        inbox.Validate(new GetFeedbackReportsQuery(Source: "Guest", Reader: "StudioOwner", Assignee: "none")).IsValid.Should().BeTrue();
        inbox.Validate(new GetFeedbackReportsQuery(Assignee: _admin.ToString())).IsValid.Should().BeTrue();
        ErrorsOf(inbox.Validate(new GetFeedbackReportsQuery(Source: "guest", Reader: "1", Assignee: "me"))).Should().BeEquivalentTo("Source", "Reader", "Assignee");

        GetSupportFiguresValidator figures = new();
        new[] { 7, 30, 90 }.Should().OnlyContain(d => figures.Validate(new GetSupportFiguresQuery(d)).IsValid);
        new[] { 0, 8, 365 }.Should().OnlyContain(d => !figures.Validate(new GetSupportFiguresQuery(d)).IsValid);
    }

    [Fact]
    public void WhatTheOwnerDid_IsRecordedWithTheStatusOnly() =>
        AuditMetadataBuilder.Build(new UpdateStudioSupportRequestStatusCommand(Guid.NewGuid(), "Resolved")).Should().Be("{\"status\":\"Resolved\"}");

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private async Task<FeedbackReport> RequestAsync(SupportRoute reader = SupportRoute.PlatformAdmin, Guid? chat = null)
    {
        FeedbackReport request = FeedbackReport.CreateFromAssistant(
            Guid.NewGuid(), "client", _studio, "Ink Soul", "Please help me with this.", SupportCategory.Other, reader, false, chat);
        _db.FeedbackReports.Add(request);
        await _db.SaveChangesAsync();
        return request;
    }

    private async Task<Guid> ChatAsync(DateTime? startedAt = null)
    {
        SupportConversation chat = SupportConversation.ForUser(Guid.NewGuid(), _studio, ["client"], startedAt ?? Now.UtcDateTime);
        _db.SupportConversations.Add(chat);
        _db.SupportMessages.AddRange(
            new SupportMessage { ConversationId = chat.Id, Number = 1, Sender = SupportMessage.FromPerson, Text = ChatText, CreatedAt = chat.CreatedAt },
            new SupportMessage
            {
                ConversationId = chat.Id,
                Number = 2,
                Sender = SupportMessage.FromAssistant,
                Text = "I'm sorry you're dealing with that.",
                Outcome = SupportOutcomes.Escalated,
                SensitiveCategory = "harassment",
                InputTokens = 10,
                OutputTokens = 20,
                LatencyMs = 30,
                Helpful = false,
                CreatedAt = chat.CreatedAt,
            });
        await _db.SaveChangesAsync();
        return chat.Id;
    }

    private Task SetStatusAsync(Guid id, string status, Guid studio)
    {
        ICurrentTenant tenant = Tenant(studio);
        tenant.IsSet.Returns(studio != Guid.Empty);
        return new UpdateStudioSupportRequestStatusHandler(_db, tenant).Handle(new UpdateStudioSupportRequestStatusCommand(id, status), default);
    }

    private Task<SupportChatTextResponse> ReadAsync(ReadSupportChatCommand command) =>
        new ReadSupportChatHandler(_db, User(_admin, "admin"), new FixedTimeProvider(Now)).Handle(command, default);

    private Task<SupportChatFiguresResponse> FiguresAsync(Guid request) =>
        new GetSupportChatFiguresHandler(_db, new FixedTimeProvider(Now)).Handle(new GetSupportChatFiguresQuery(request), default);

    private Task<TResponse> ThroughAuditAsync<TRequest, TResponse>(TRequest command, Func<Task<TResponse>> handle) where TRequest : notnull =>
        new AuditLogBehavior<TRequest, TResponse>(_db, User(_admin, "admin"), Substitute.For<ICurrentTenant>()).Handle(command, _ => handle(), default);

    private Task ThroughAuditAsync<TRequest>(TRequest command, Func<Task> handle) where TRequest : notnull =>
        ThroughAuditAsync<TRequest, Unit>(command, async () => { await handle(); return Unit.Value; });

    private static IEnumerable<string> ErrorsOf(ValidationResult result) => result.Errors.Select(e => e.PropertyName);
}
