using FluentAssertions;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Application.Feedback.Validators;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.Feedback;

/// <summary>SUPPORT-ASSISTANT 17.1: a request to a person, from a signed-in person and from a visitor.</summary>
public class SendSupportRequestTests
{
    private const string OwnerAddress = "owner@example.test";
    private const string VisitorAddress = "visitor@example.test";
    private const string Text = "My booking shows the wrong day.\nIt should be Friday.";
    private const string Studio = nameof(SupportRoute.StudioOwner);
    private const string Team = nameof(SupportRoute.PlatformAdmin);
    private static readonly DateTime Now = new(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly MutableTimeProvider _clock = new(Now);
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly IR2Service _storage;
    private readonly Guid _me = Guid.NewGuid();
    private readonly Guid _studioId = Guid.NewGuid();
    private string _role = "client";
    private string _email = "client@example.test";
    private Guid _current;

    public SendSupportRequestTests()
    {
        _storage = FakeStorage.CreateHolding(_files);
        _current = _studioId;
        _appSettings.BaseUrl.Returns("https://app.example.test");
        AddStudio(_studioId, "Ink Soul", OwnerAddress);
    }

    [Fact]
    public async Task ARequestForTheStudio_ReachesItsOwner_WithoutTheText()
    {
        SupportRequestSentResponse sent = await SendAsync(Studio, category: "Studio");

        FeedbackReport saved = _db.FeedbackReports.Single();
        sent.Should().Be(new SupportRequestSentResponse(saved.Id, SupportReference.For(saved.Id), Studio));
        (saved.StudioId, saved.SubmitterUserId, saved.SubmitterRole, saved.StudioName).Should().Be((_studioId, _me, "client", "Ink Soul"));
        (saved.Type, saved.Category, saved.RoutedTo, saved.Source).Should().Be(
            (FeedbackType.SupportRequest, SupportCategory.Studio, SupportRoute.StudioOwner, SupportSource.Form));
        (saved.Title, saved.Body).Should().Be(("My booking shows the wrong day.", Text));
        saved.SupportEmailedAt.Should().Be(Now);
        await OnlyEmailAsync(OwnerAddress, "/support-requests");
    }

    [Fact]
    public async Task ARequestForTheTeam_ReachesTheTeam()
    {
        (await SendAsync(Team)).RoutedTo.Should().Be(Team);
        await OnlyEmailAsync(PlatformContacts.SupportEmail, "/platform/feedback");
    }

    [Theory]
    [InlineData("The artist touched me and I don't feel safe.")]
    [InlineData("I'm calling a lawyer about my deposit.")]
    [InlineData("I want to die and I don't know who to tell.")]
    public async Task ASeriousText_GoesToTheTeam_WhateverWasPicked(string text)
    {
        (await SendAsync(Studio, text)).RoutedTo.Should().Be(Team);
        await OnlyEmailAsync(PlatformContacts.SupportEmail, "/platform/feedback");
    }

    [Fact]
    public async Task ASeriousText_CountsEvenWhenAMoreUrgentGroupIsInItToo() =>
        // Medical comes first in the chat and may go to the studio; the harassment in the same text may not.
        (await SendAsync(Studio, "It looks infected and the artist threatened me.")).RoutedTo.Should().Be(Team);

    [Fact]
    public async Task ASeriousChat_GoesToTheTeam_AlsoWhenTheTextSaysNothingOfIt()
    {
        Guid chat = AddChat(_me, "medical,harassment");
        (await SendAsync(Studio, conversationId: chat)).RoutedTo.Should().Be(Team);
        FeedbackReport saved = _db.FeedbackReports.Single();
        (saved.SupportConversationId, saved.Source, saved.StudioId).Should().Be((chat, SupportSource.Assistant, _studioId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("medical")]
    [InlineData("policy")]
    public async Task AnyOtherChat_LeavesTheChoice(string? topics) =>
        (await SendAsync(Studio, conversationId: AddChat(_me, topics))).RoutedTo.Should().Be(Studio);

    [Fact]
    public async Task ATopicTheFileNoLongerHas_IsForTheTeam() =>
        (await SendAsync(Studio, conversationId: AddChat(_me, "renamed-since"))).RoutedTo.Should().Be(Team);

    [Fact]
    public async Task ARequestAboutTheOwner_NeverReachesTheOwner()
    {
        (await SendAsync(Studio, aboutOwner: true)).RoutedTo.Should().Be(Team);
        _db.FeedbackReports.Single().AboutStudioOwner.Should().BeTrue();
        await OnlyEmailAsync(PlatformContacts.SupportEmail, "/platform/feedback");
    }

    [Theory]
    [InlineData("owner", "somebody@example.test")]
    [InlineData("artist", "OWNER@example.test")]
    public async Task TheOwnersOwnRequest_GoesToTheTeam(string role, string email)
    {
        (_role, _email) = (role, email);
        (await SendAsync(Studio)).RoutedTo.Should().Be(Team);
    }

    [Fact]
    public async Task AnArtistsRequest_CanGoToTheOwner()
    {
        _role = "artist";
        (await SendAsync(Studio)).RoutedTo.Should().Be(Studio);
    }

    [Fact]
    public async Task AStudioWithoutAnAddress_GetsNothing_AndTheTeamDoes()
    {
        _current = Guid.NewGuid();
        AddStudio(_current, "No address", "");
        (await SendAsync(Studio)).RoutedTo.Should().Be(Team);
    }

    [Fact]
    public async Task SomeoneInNoStudio_NamesOneOfTheirs_OrNone()
    {
        _current = Guid.Empty;
        Guid other = Guid.NewGuid();
        AddStudio(other, "Not theirs", "other@example.test");
        _db.Clients.Add(new Client { StudioId = _studioId, UserId = _me, FirstName = "Test", LastName = "Client", Email = _email });
        await _db.SaveChangesAsync();

        (await SendAsync(Studio, studioId: _studioId)).RoutedTo.Should().Be(Studio);
        (await SendAsync(Studio)).RoutedTo.Should().Be(Team);
        await FluentActions.Awaiting(() => SendAsync(Studio, studioId: other)).Should().ThrowAsync<NotFoundException>();

        FeedbackReport withoutStudio = _db.FeedbackReports.Single(r => r.StudioId == null);
        withoutStudio.StudioName.Should().Be("TattooOS");
        _db.FeedbackReports.Should().HaveCount(2);
    }

    [Fact]
    public async Task InsideAStudio_AnotherOneCantBeNamed()
    {
        Guid other = Guid.NewGuid();
        AddStudio(other, "Also theirs", "other@example.test");
        _db.Clients.Add(new Client { StudioId = other, UserId = _me, FirstName = "Test", LastName = "Client", Email = _email });
        await _db.SaveChangesAsync();

        await FluentActions.Awaiting(() => SendAsync(Studio, studioId: other)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task SomeoneElsesChat_IsNotFound_AndNothingIsSent()
    {
        await FluentActions.Awaiting(() => SendAsync(Team, conversationId: AddChat(Guid.NewGuid(), null))).Should().ThrowAsync<NotFoundException>();
        _db.FeedbackReports.Should().BeEmpty();
        _notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AFailedEmail_KeepsTheRequest_AndTheLogHasNoWordOfIt()
    {
        FailEveryEmail();
        ListLogger<SendSupportRequestHandler> log = new();

        await SendAsync(Studio, log: log);

        _db.FeedbackReports.Single().SupportEmailedAt.Should().BeNull("the next reply may email at once");
        log.Entries.Should().ContainSingle().Which.Message.Should().NotContainAny(OwnerAddress, _email, "booking", "Ink Soul");
    }

    // ── A visitor ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task AVisitorsRequest_GoesToTheTeam_AndKeepsTheirAddress()
    {
        SupportRequestSentResponse sent = await SendAsVisitorAsync(Text);

        sent.RoutedTo.Should().Be(Team);
        FeedbackReport saved = _db.FeedbackReports.Single();
        (saved.StudioId, saved.SubmitterUserId, saved.GuestEmail, saved.SubmitterRole, saved.StudioName, saved.Source).Should().Be(
            ((Guid?)null, (Guid?)null, VisitorAddress, "guest", "TattooOS", SupportSource.Guest));
        await OnlyEmailAsync(PlatformContacts.SupportEmail, "/platform/feedback");
    }

    [Fact]
    public async Task WhereVisitorsAreSwitchedOff_ThereIsNoSuchThing()
    {
        await FluentActions.Awaiting(() => SendAsVisitorAsync(Text, on: false)).Should().ThrowAsync<NotFoundException>();
        _db.FeedbackReports.Should().BeEmpty();
    }

    [Fact]
    public async Task AVisitorsAddress_NeverReachesALog_OrTheTeamsEmail()
    {
        ListLogger<SendGuestSupportRequestHandler> log = new();
        FailEveryEmail();
        await SendAsVisitorAsync(Text, log: log);

        log.Entries.Should().ContainSingle().Which.Message.Should().NotContain("visitor@");
        _notifications.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<string>().Should().NotContain(a => a.Contains("visitor@"));
    }

    [Theory]
    [InlineData(VisitorAddress, true, Text, true)]
    [InlineData(VisitorAddress, false, Text, false)]
    [InlineData("", true, Text, false)]
    [InlineData("not an address", true, Text, false)]
    [InlineData("visitor@example.test\r\nBcc: x@example.test", true, Text, false)]
    [InlineData(VisitorAddress, true, "too short", false)]
    [InlineData(VisitorAddress, true, "         short           ", false)]
    public void AVisitor_NeedsAnAddressTheConsentAndAText(string email, bool consent, string text, bool isFine)
    {
        ValidationResult result = new SendGuestSupportRequestValidator().Validate(
            new SendGuestSupportRequestCommand(text, email, consent, null, new SupportGuest(null, null)));
        result.IsValid.Should().Be(isFine);
        // FluentValidation's own words begin with the property's name in quotes. A person reads these.
        result.Errors.Should().OnlyContain(e => !e.ErrorMessage.StartsWith('\''));
    }

    [Theory]
    [InlineData("Studio", Studio, 10, true)]
    [InlineData("other", "platformadmin", 2000, true)]
    [InlineData("Money", Team, 100, false)]
    [InlineData("Other", "Everyone", 100, false)]
    [InlineData("Other", "1", 100, false)]
    [InlineData("Other", Team, 9, false)]
    [InlineData("Other", Team, 2001, false)]
    public void ARequest_NeedsAKnownCategoryAReaderAndAText(string category, string reader, int length, bool isFine) =>
        new SendSupportRequestValidator().Validate(new SendSupportRequestCommand(new string('a', length), category, reader, false, null, null))
            .IsValid.Should().Be(isFine);

    // ── New answers ──────────────────────────────────────────────────────────────

    [Fact]
    public async Task AnAnswer_IsNewUntilTheRequesterOpensIt_AndOnlyTheyCanDoThat()
    {
        FeedbackReport request = await SentRequestAsync();
        (await NewAnswersAsync()).Should().Be(0);
        await AnswerAsync(request, _me, "client", minutes: 1);
        (await NewAnswersAsync()).Should().Be(0, "their own words are no news");
        await AnswerAsync(request, Guid.NewGuid(), "admin", minutes: 2);
        (await NewAnswersAsync()).Should().Be(1);
        (await MineAsync()).Single().HasNewAnswer.Should().BeTrue();

        foreach (string role in new[] { "admin", "owner" })
            await FluentActions.Awaiting(() => ReadAsync(request, Guid.NewGuid(), role)).Should().ThrowAsync<NotFoundException>();
        (await NewAnswersAsync()).Should().Be(1);

        _clock.Advance(TimeSpan.FromMinutes(3));
        await ReadAsync(request, _me, "client");
        (await NewAnswersAsync()).Should().Be(0);
        (await MineAsync()).Single().HasNewAnswer.Should().BeFalse();

        await AnswerAsync(request, Guid.NewGuid(), "owner", minutes: 4);
        (await NewAnswersAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ABugReport_HasNoNewAnswer_BecauseNoPageShowsOne()
    {
        FeedbackReport bug = FeedbackReport.Create(_studioId, _me, "client", "Ink Soul", FeedbackType.BugReport, "Bug", "Something is broken.");
        _db.FeedbackReports.Add(bug);
        await _db.SaveChangesAsync();
        await AnswerAsync(bug, Guid.NewGuid(), "admin", minutes: 1);

        (await NewAnswersAsync()).Should().Be(0);
        (await MineAsync()).Single().HasNewAnswer.Should().BeFalse();
    }

    [Fact]
    public async Task MyRequests_AreTheOnesOfThisStudioAndTheOnesWithoutOne()
    {
        await SendAsync(Studio);
        _current = Guid.Empty;
        await SendAsync(Team);
        (await MineAsync()).Should().HaveCount(2, "in no studio, all of them");
        _current = Guid.NewGuid();
        (await MineAsync()).Should().ContainSingle().Which.RoutedTo.Should().Be(Team);
        _current = _studioId;
        (await MineAsync()).Should().HaveCount(2);
    }

    // ── Pictures (17.3) ──────────────────────────────────────────────────────────

    [Fact]
    public async Task PicturesGoWithTheRequest_AsItsOwnCopies()
    {
        SupportScreenshot[] pictures = [AddPicture(_me), AddPicture(_me), AddPicture(_me)];
        await SendAsync(Team, pictures: pictures.Select(p => p.Id).ToArray());

        List<string> copies = _db.FeedbackReports.Single().AttachmentUrls;
        copies.Should().HaveCount(3).And.OnlyContain(c => c.StartsWith("https://private.invalid/feedback/", StringComparison.Ordinal));
        copies.Should().NotIntersectWith(pictures.Select(p => p.ImageUrl));
        _db.SupportScreenshots.Should().OnlyContain(p => p.SentToPersonAt == Now);
        (await MineAsync()).Single().AttachmentUrls.Should().HaveCount(3).And.OnlyContain(u => u.StartsWith("https://signed.test/private-bucket/feedback/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ARequestWithAPictureThatIsntTheirs_IsNotSent()
    {
        SupportScreenshot theirs = AddPicture(Guid.NewGuid());
        await FluentActions.Awaiting(() => SendAsync(Team, pictures: theirs.Id)).Should().ThrowAsync<NotFoundException>();
        await FluentActions.Awaiting(() => SendAsVisitorAsync(Text, pictures: theirs.Id)).Should().ThrowAsync<NotFoundException>();
        _db.FeedbackReports.Should().BeEmpty();
        _files.Should().ContainSingle();
    }

    [Fact]
    public async Task AVisitorsPicture_GoesWithTheirRequest()
    {
        string token = SupportCaller.NewSessionToken();
        SupportScreenshot picture = AddPicture(null, SupportCaller.Visitor(new SupportGuest(token, null)).GuestSessionHash);
        await SendAsVisitorAsync(Text, token: token, pictures: picture.Id);
        _db.FeedbackReports.Single().AttachmentUrls.Should().ContainSingle();
    }

    [Fact]
    public void MoreThanThreePictures_AreTooMany()
    {
        Guid[] Ids(int count) => Enumerable.Range(0, count).Select(_ => Guid.NewGuid()).ToArray();
        SendSupportRequestCommand Signed(int count) => new(Text, "Other", Team, false, null, null, Ids(count));
        SendGuestSupportRequestCommand Visitors(int count) => new(Text, VisitorAddress, true, null, new SupportGuest(null, null), Ids(count));
        new SendSupportRequestValidator().Validate(Signed(3)).IsValid.Should().BeTrue();
        new SendGuestSupportRequestValidator().Validate(Visitors(3)).IsValid.Should().BeTrue();
        new SendSupportRequestValidator().Validate(Signed(4)).Errors.Should().ContainSingle().Which.ErrorMessage.Should().Be("You can send up to 3 pictures.");
        new SendGuestSupportRequestValidator().Validate(Visitors(4)).Errors.Should().ContainSingle();
    }

    private SupportScreenshot AddPicture(Guid? owner, string? guestHash = null)
    {
        string key = $"support-screenshots/{Guid.NewGuid():N}.png";
        _files[key] = TestPictures.Png(1200, 800);
        SupportScreenshot row = SupportScreenshot.Create(owner, guestHash, FakeStorage.PrivateRef(key), Now);
        _db.SupportScreenshots.Add(row);
        _db.SaveChanges();
        return row;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private void AddStudio(Guid id, string name, string ownerEmail)
    {
        _db.Studios.Add(new Studio { Id = id, Name = name, Slug = id.ToString("N")[..8], City = "Porto", OwnerEmail = ownerEmail, IsActive = true });
        _db.SaveChanges();
    }

    private Guid AddChat(Guid owner, string? topics)
    {
        SupportConversation chat = SupportConversation.ForUser(owner, _studioId, ["client"], Now);
        _db.SupportConversations.Add(chat);
        _db.SupportMessages.Add(new SupportMessage
        {
            ConversationId = chat.Id,
            Number = 2,
            Sender = SupportMessage.FromAssistant,
            Text = "An answer",
            SensitiveCategory = topics,
            CreatedAt = Now,
            ExpiresAt = Now.AddDays(7),
        });
        _db.SaveChanges();
        return chat.Id;
    }

    private ICurrentUser Caller(Guid id, string role)
    {
        ICurrentUser user = User(id, role);
        user.Email.Returns(_email);
        return user;
    }

    private Task<SupportRequestSentResponse> SendAsync(
        string reader, string text = Text, string category = "Other", bool aboutOwner = false, Guid? studioId = null, Guid? conversationId = null,
        ILogger<SendSupportRequestHandler>? log = null, params Guid[] pictures) =>
        new SendSupportRequestHandler(
                _db, Caller(_me, _role), Tenant(_current), Rules, Pictures(_db, _clock, storage: _storage), _notifications, _appSettings, _clock,
                log ?? new ListLogger<SendSupportRequestHandler>())
            .Handle(new SendSupportRequestCommand(text, category, reader, aboutOwner, studioId, conversationId, pictures), default);

    private Task<SupportRequestSentResponse> SendAsVisitorAsync(
        string text, bool on = true, ILogger<SendGuestSupportRequestHandler>? log = null, string? token = null, params Guid[] pictures) =>
        new SendGuestSupportRequestHandler(
                // The assistant itself is off and has no key: a person answers these.
                _db, Settings(enabled: false, guests: on, key: null), Pictures(_db, _clock, storage: _storage), _notifications, _appSettings, _clock,
                log ?? new ListLogger<SendGuestSupportRequestHandler>())
            .Handle(new SendGuestSupportRequestCommand(text, VisitorAddress, true, null, new SupportGuest(token, null), pictures), default);

    private void FailEveryEmail() =>
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("The mail service is down."));

    private async Task OnlyEmailAsync(string to, string path)
    {
        await _notifications.Received(1).SendEmailAsync(
            to, Arg.Any<string>(), Arg.Is<string>(b => b.Contains($"https://app.example.test{path}") && !b.Contains("booking")), Arg.Any<CancellationToken>());
        _notifications.ReceivedCalls().Should().ContainSingle();
    }

    private async Task<FeedbackReport> SentRequestAsync()
    {
        await SendAsync(Studio);
        return _db.FeedbackReports.Single();
    }

    private async Task AnswerAsync(FeedbackReport request, Guid author, string role, int minutes)
    {
        FeedbackMessage message = FeedbackMessage.Create(request.Id, author, role, "An answer");
        _db.FeedbackMessages.Add(message);
        _db.Entry(message).Property(m => m.CreatedAt).CurrentValue = Now.AddMinutes(minutes);
        await _db.SaveChangesAsync();
    }

    private async Task<int> NewAnswersAsync() =>
        (await new GetNewSupportAnswersHandler(_db, Caller(_me, _role), Tenant(_current)).Handle(new GetNewSupportAnswersQuery(), default)).Count;

    private Task<List<MyFeedbackReportResponse>> MineAsync() =>
        new GetMyFeedbackReportsHandler(_db, Caller(_me, _role), Tenant(_current), FakeStorage.Create()).Handle(new GetMyFeedbackReportsQuery(), default);

    private Task ReadAsync(FeedbackReport request, Guid reader, string role) =>
        new MarkSupportRequestReadHandler(_db, Caller(reader, role), Tenant(_studioId), _clock)
            .Handle(new MarkSupportRequestReadCommand(request.Id), default);
}
