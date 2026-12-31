using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.SupportAssistant.SupportAssistantTestData;

namespace Pena_e_Arte.UnitTests.SupportAssistant;

/// <summary>The twelve steps of a message. The counting itself runs on MySQL and Redis: SupportQuotaIntegrationTests.</summary>
public class SendSupportMessageTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    private const string Question = "how do I move my appointment";

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ISupportArticleSearch _search = Substitute.For<ISupportArticleSearch>();
    private readonly ISupportQuota _quota = Substitute.For<ISupportQuota>();
    private readonly ISupportModelClient _model = Substitute.For<ISupportModelClient>();
    private readonly FiguresInMemory _figures = new();
    private readonly ListLogger<SendSupportMessageHandler> _log = new();
    private readonly Guid _me = Guid.NewGuid();
    private readonly Guid _studio = Guid.NewGuid();
    private readonly SupportSection _section = Section(targets: "reschedule-button");
    private readonly SupportQuotaPlace _place = new(null, ["studio:x"], "2026-12");
    private string[] _roles = ["client"];
    private readonly Dictionary<string, byte[]> _files = [];
    private readonly IR2Service _storage;
    private SupportSettings _settings = Settings();

    public SendSupportMessageTests()
    {
        _storage = FakeStorage.CreateHolding(_files);
        _model.TakesPictures.Returns(true);
        _search.SearchAsync(default!, default!, default, default).ReturnsForAnyArgs([_section]);
        _search.ByIdsAsync(default!, default!, default).ReturnsForAnyArgs([]);
        _quota.TakeAsync(default!).ReturnsForAnyArgs(_place);
        ModelSays(Answer());
    }

    private void ModelSays(string? text) =>
        _model.AskAsync(default!, default!).ReturnsForAnyArgs(new SupportModelReply(true, text, new SupportTokens(1000, 200, 3000, 0)));

    private async Task<Guid> ChatAsync()
    {
        SupportConversation chat = SupportConversation.ForUser(_me, _studio, _roles, Now.UtcDateTime);
        _db.SupportConversations.Add(chat);
        await _db.SaveChangesAsync();
        return chat.Id;
    }

    private Task<SupportMessageResponse> SendAsync(Guid chat, string text, string? route = null, SupportGuest? guest = null, Guid? picture = null)
    {
        FixedTimeProvider clock = new(Now);
        return new SendSupportMessageHandler(
                _db, User(_me, _roles), Tenant(_studio), new SupportAvailability(_settings, _figures, clock), Rules,
                new SupportRetrieval(_search, Kb, _settings), Kb, _settings, _quota, _model, _figures,
                Pictures(_db, clock, _settings, _storage), clock, _log)
            .Handle(new SendSupportMessageCommand(chat, text, route, guest, picture), default);
    }

    private async Task NothingWasCountedOrSentAsync()
    {
        await _quota.DidNotReceiveWithAnyArgs().TakeAsync(default!);
        await _model.DidNotReceiveWithAnyArgs().AskAsync(default!, default!);
    }

    private static string TextOf(SupportMessageResponse response) => SupportBlocks.ToText(response.Blocks);

    [Fact]
    public async Task AQuestion_IsAnsweredFromTheArticles_StoredAndCounted()
    {
        ModelSays(Answer(route: "/appointments", target: "reschedule-button"));
        Guid chat = await ChatAsync();

        SupportMessageResponse response = await SendAsync(chat, $"  {Question} ", "/clients/8d6f0c1e-1111-4222-8333-444455556666?tab=x");

        response.Outcome.Should().Be(SupportOutcomes.Answered);
        response.Handoff.Should().BeFalse();
        response.SuggestedRoute.Should().Be("/appointments");
        response.Sources.Should().Equal(new SupportSourceResponse(_section.Slug, _section.Title));
        List<SupportMessage> stored = await _db.SupportMessages.OrderBy(m => m.Number).ToListAsync();
        stored.Select(m => (m.Number, m.Sender, m.Text)).Should().Equal(
            (1, SupportMessage.FromPerson, Question), (2, SupportMessage.FromAssistant, "Open the appointment and tap Reschedule."));
        stored.Should().OnlyContain(m => m.Route == "/clients/:id" && m.ExpiresAt == Now.UtcDateTime.AddDays(7));
        stored[1].CitedSectionIds.Should().Equal(_section.Id);
        (stored[1].InputTokens, stored[1].OutputTokens, stored[1].PromptVersion).Should().Be((4000, 200, SupportPrompt.Version));
        _figures.Total.Should().BeEquivalentTo(new { Answered = 1, ModelCalls = 1, FailedCalls = 0, NoAnswer = 0 }, o => o.ExcludingMissingMembers());
        // 1,000 in, 200 out and 3,000 from the cache at Haiku's prices.
        _figures.Total.CostUsd.Should().Be(0.00023m);
    }

    [Fact]
    public async Task EveryFixedReply_ComesWithoutTheModel_AndIsNeverCounted()
    {
        // "can't breathe" is medical and an emergency: the more urgent group answers.
        HashSet<string> emergency = [.. Kb.Topics.Single(t => t.Name == "emergency").Phrases];
        List<(string Message, string Reply)> cases =
        [
            .. Kb.Topics.SelectMany(t => t.Phrases.Where(p => t.Name != "medical" || !emergency.Contains(p)).Select(p => (p, t.Reply))),
            .. Kb.Intents.Identity.Phrases.Select(p => (p, SupportReplies.Identity)),
            .. Kb.Intents.Handoff.Phrases.Select(p => (p, SupportReplies.Handoff)),
            .. Kb.Intents.SmallTalk.SelectMany(g => g.Phrases.Select(p => (p, g.Reply))),
        ];
        foreach ((string message, string reply) in cases)
        {
            SupportMessageResponse response = await SendAsync(await ChatAsync(), message);
            response.Reply.Should().Be(reply, "that is the reply to \"{0}\"", message);
            TextOf(response).Should().Be(SupportReplies.Text(Kb, reply));
        }

        await NothingWasCountedOrSentAsync();
        _figures.Total.ModelCalls.Should().Be(0);
    }

    [Fact]
    public async Task ASeriousMessage_IsPassedOn_AndItsKindIsStoredButNeverLogged()
    {
        SupportMessageResponse response = await SendAsync(await ChatAsync(), "I'm calling a lawyer");

        (response.Outcome, response.Handoff).Should().Be((SupportOutcomes.Escalated, true));
        (await _db.SupportMessages.SingleAsync(m => m.Number == 2)).SensitiveCategory.Should().Be("legal");
        string line = _log.Entries.Should().ContainSingle().Subject.Message;
        line.Should().Contain("sensitive").And.NotContainAny("legal", "Legal", "lawyer");
    }

    [Fact]
    public async Task ALogLine_HasNoneOfTheText()
    {
        await SendAsync(await ChatAsync(), Question);
        _log.Entries.Should().ContainSingle().Which.Message.Should().NotContainAny("move", "Reschedule", "reschedule").And.Contain(_me.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefundQuestion_GoesToAPersonForAClient_AndToTheArticlesForAnOwner(bool owner)
    {
        // An owner who is also somebody's client is an owner.
        if (owner) _roles = ["client", "owner"];
        _search.SearchAsync(default!, default!, default, default).ReturnsForAnyArgs([Section("Refund a client", "/payments", "Open the payment and click Refund.")]);

        SupportMessageResponse response = await SendAsync(await ChatAsync(), "how do I refund a client");

        response.Reply.Should().Be(owner ? null : SupportReplies.Escalate);
        await _model.ReceivedWithAnyArgs(owner ? 1 : 0).AskAsync(default!, default!);
    }

    // SUPPORT-ASSISTANT 17.2, Appendix B: the question is asked only where a yes really reaches the studio.
    [Theory]
    [InlineData("client", "owner@example.test", null, true)]
    [InlineData("artist", "owner@example.test", null, false)]  // the offer is a client's
    [InlineData("client", "", null, false)]                    // nobody to write to
    [InlineData("client", "owner@example.test", "harassment", false)]
    public async Task AMedicalQuestion_OffersToTellTheStudio_OnlyWhereThatReachesIt(string role, string ownerEmail, string? saidBefore, bool offered)
    {
        _roles = [role];
        _db.Studios.Add(new Studio { Id = _studio, Name = "Ink Soul", OwnerEmail = ownerEmail });
        Guid chat = await ChatAsync();
        if (saidBefore is not null) await SendAsync(chat, PhraseOf(saidBefore));

        SupportMessageResponse response = await SendAsync(chat, PhraseOf("medical"));

        response.Reply.Should().Be("tier1Medical");
        response.OffersStudio.Should().Be(offered);
        TextOf(response).Contains(Kb.Replies["studioOffer"]).Should().Be(offered);
        TextOf(response).Should().NotContain("{").And.NotEndWith(" ");
    }

    [Fact]
    public async Task AMedicalQuestion_InNoStudio_OffersNothing()
    {
        SupportMessageResponse response = await SendAsync(await ChatAsync(), PhraseOf("medical"));
        (response.Reply, response.OffersStudio).Should().Be(("tier1Medical", false));
    }

    private static string PhraseOf(string topic) => Kb.Topics.Single(t => t.Name == topic).Phrases[0];

    [Fact]
    public async Task AreYouABot_LetMeTalkToAPerson_GetsBoth()
    {
        SupportMessageResponse response = await SendAsync(await ChatAsync(), "are you a bot? let me talk to a person");
        (response.Reply, response.Handoff, response.Outcome).Should().Be((SupportReplies.Identity, true, SupportOutcomes.Escalated));
    }

    [Fact]
    public async Task Yes_OpensThePageThatWasOffered()
    {
        ModelSays(Answer(route: "/appointments", target: "reschedule-button"));
        Guid chat = await ChatAsync();
        await SendAsync(chat, Question);

        SupportMessageResponse yes = await SendAsync(chat, "Yes please!");

        (yes.Reply, yes.SuggestedRoute, yes.SuggestedTarget).Should().Be((SupportReplies.ShowMe, "/appointments", "reschedule-button"));
        await _model.ReceivedWithAnyArgs(1).AskAsync(default!, default!);
    }

    [Fact]
    public async Task Yes_ToAPerson_PassesItOn_AndOkWithoutAnOffer_IsSmallTalk()
    {
        _search.SearchAsync(default!, default!, default, default).ReturnsForAnyArgs([]);
        Guid chat = await ChatAsync();
        (await SendAsync(chat, "ok")).Reply.Should().Be("smallTalkOkay");
        (await SendAsync(chat, "what is the meaning of tides")).Reply.Should().Be(SupportReplies.NoAnswer);

        (await SendAsync(chat, "ok")).Reply.Should().Be(SupportReplies.Handoff);
    }

    [Fact]
    public async Task NoArticle_NoAnswer_AndNothingIsCounted()
    {
        _search.SearchAsync(default!, default!, default, default).ReturnsForAnyArgs([]);

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Outcome, response.Handoff).Should().Be((SupportReplies.NoAnswer, SupportOutcomes.NoAnswer, true));
        await NothingWasCountedOrSentAsync();
    }

    [Fact]
    public async Task AFullPool_SaysSo_AndTheModelIsntAsked()
    {
        _quota.TakeAsync(default!).ReturnsForAnyArgs(SupportQuotaPlace.None(SupportQuotaPlace.FullForPerson));

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Outcome, response.Handoff).Should().Be(("quotaPersonal", SupportOutcomes.QuotaBlocked, true));
        await _model.DidNotReceiveWithAnyArgs().AskAsync(default!, default!);
    }

    [Fact]
    public async Task AFailedCall_GivesItsPlaceBack_AndCostsNothing()
    {
        _model.AskAsync(default!, default!).ReturnsForAnyArgs(SupportModelReply.Failed);

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Handoff).Should().Be((SupportReplies.Error, true));
        await _quota.Received(1).GiveBackAsync(_place);
        (_figures.Total.FailedCalls, _figures.Total.CostUsd).Should().Be((1, 0m));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("{\"outcome\":\"answered\",\"citedSectionIds\":[\"S9\"],\"blocks\":[{\"kind\":\"paragraph\",\"items\":[[{\"text\":\"x\"}]]}]}")]
    public async Task AnAnswerThatCantBeUsed_IsPaidFor_AndKeepsItsPlace(string? text)
    {
        ModelSays(text);

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Handoff).Should().Be((SupportReplies.NoAnswer, true));
        await _quota.DidNotReceiveWithAnyArgs().GiveBackAsync(default!);
        _figures.Total.CostUsd.Should().BePositive();
    }

    [Fact]
    public async Task TheModelMayAskForAPerson()
    {
        ModelSays(Answer(outcome: "escalated", cited: []));
        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);
        (response.Reply, response.Outcome, response.Handoff).Should().Be((SupportReplies.Escalate, SupportOutcomes.Escalated, true));
    }

    [Theory]
    [InlineData("selfHarm")]
    [InlineData("emergency")]
    [InlineData("medical")]
    [InlineData("harassment")]
    [InlineData("legal")]
    [InlineData("policy")]
    public async Task ASeriousMessageInWordsNobodyListed_GetsItsFixedReply_WhenTheModelNamesTheGroup(string group)
    {
        ModelSays(Answer("Don't worry about it.", group, cited: []));

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Outcome, response.Reply, response.Handoff).Should().Be(
            (SupportOutcomes.Escalated, Kb.Topics.Single(t => t.Name == group).Reply, true));
        TextOf(response).Should().NotContain("Don't worry");
        (await _db.SupportMessages.SingleAsync(m => m.Number == 2)).SensitiveCategory.Should().Be(group);
        _log.Entries.Should().ContainSingle().Which.Message.Should().NotContain(group);
    }

    [Fact]
    public async Task ARefundQuestionOfAnArtist_ThatTheModelPassesOn_GoesToAPerson_WithoutBeingSensitive()
    {
        _roles = ["artist"];
        ModelSays(Answer(outcome: "policy", cited: []));

        (await SendAsync(await ChatAsync(), Question)).Reply.Should().Be(SupportReplies.Escalate);
        (await _db.SupportMessages.SingleAsync(m => m.Number == 2)).SensitiveCategory.Should().BeNull();
    }

    [Fact]
    public async Task WhoIsAnswering_IsNeverAnsweredInTheModelsWords()
    {
        ModelSays(Answer("Yes, somebody from the team reads this.", SupportPrompt.AsksWhoAnswers, cited: []));

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Outcome, response.Handoff).Should().Be((SupportReplies.Identity, SupportOutcomes.FixedReply, false));
        TextOf(response).Should().Be(SupportReplies.Text(Kb, SupportReplies.Identity));
    }

    [Fact]
    public async Task TheModel_GetsTheSections_ThePage_TheRoles_AndTheLastSixMessages()
    {
        string asked = string.Empty;
        _model.AskAsync(Arg.Any<string>(), Arg.Do<string>(user => asked = user)).Returns(new SupportModelReply(true, Answer(), SupportTokens.None));
        Guid chat = await ChatAsync();
        for (int i = 1; i <= 4; i++) await SendAsync(chat, $"question number{i} about <sections> & more");

        await SendAsync(chat, Question, "/appointments");

        asked.Should().Contain("<section id=\"S1\" article=\"Reschedule an appointment\"").And.Contain("<page>/appointments</page>")
            .And.Contain("<asked-by>client</asked-by>").And.EndWith($"<message>{Question}</message>")
            .And.Contain("number2 about &lt;sections&gt; &amp; more").And.NotContain("number1");
        asked.Should().NotContainAny(_me.ToString(), _studio.ToString(), _section.Id.ToString());
    }

    [Fact]
    public async Task AFollowUp_BringsWhatTheLastAnswerStoodOn()
    {
        SupportSection earlier = Section("Time off for artists");
        Guid chat = await ChatAsync();
        await SendAsync(chat, Question);
        _search.ByIdsAsync(Arg.Is<IReadOnlyList<Guid>>(ids => ids.SequenceEqual(new[] { _section.Id })), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns([earlier]);

        SupportMessageResponse response = await SendAsync(chat, "and for artists?");

        response.Sources.Should().Equal([new SupportSourceResponse(earlier.Slug, earlier.Title)], "few words: what was cited comes first, as S1");
        await _search.Received().SearchAsync(Arg.Is<string>(w => w.Contains("appointment") && w.Contains("artists")), Arg.Any<IReadOnlyList<string>>(), SupportRetrieval.Candidates, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false, true, "key")]
    [InlineData(true, true, null)]
    [InlineData(true, true, " ")]
    public async Task SwitchedOff_OrWithoutAKey_ThereIsNothingHere(bool enabled, bool guests, string? key)
    {
        _settings = Settings(enabled, guests, key);
        Guid chat = await ChatAsync();

        await FluentActions.Awaiting(() => SendAsync(chat, Question)).Should().ThrowAsync<NotFoundException>();
        await NothingWasCountedOrSentAsync();
        (await ConfigAsync(guest: false)).AssistantEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task VisitorsHaveTheirOwnSwitch()
    {
        _settings = Settings(guests: false);
        await FluentActions.Awaiting(() => SendAsync(Guid.NewGuid(), Question, guest: new SupportGuest("t", null))).Should().ThrowAsync<NotFoundException>();
        (await ConfigAsync(guest: true)).AssistantEnabled.Should().BeFalse();
        (await ConfigAsync(guest: false)).AssistantEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task AboveTheMonthsCeiling_OnlyTheModelIsQuiet_UntilTheMonthEnds()
    {
        await _figures.AddAsync(new DateOnly(2026, 12, 1), "owner", new SupportFigureChange { CostUsd = 30m }, default);

        SupportMessageResponse response = await SendAsync(await ChatAsync(), Question);

        (response.Reply, response.Outcome).Should().Be((SupportQuotaPlace.FullForEveryone, SupportOutcomes.QuotaBlocked));
        SupportBlocks.ToText(response.Blocks).Should().Be("I've answered all I can this month. You can still search the guides or talk to a person.");
        await NothingWasCountedOrSentAsync();
        (await ConfigAsync(guest: false)).AssistantEnabled.Should().BeFalse();
        (await ConfigAsync(guest: false, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero))).AssistantEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task SomeoneElsesChat_AnExpiredOne_AndAFullOne_TakeNoMessage()
    {
        SupportConversation theirs = SupportConversation.ForUser(Guid.NewGuid(), _studio, ["client"], Now.UtcDateTime);
        SupportConversation old = SupportConversation.ForUser(_me, _studio, ["client"], Now.UtcDateTime.AddDays(-7));
        SupportConversation visitors = SupportConversation.ForGuest("somehash", ["guest"], Now.UtcDateTime);
        _db.SupportConversations.AddRange(theirs, old, visitors);
        await _db.SaveChangesAsync();
        foreach (SupportConversation chat in new[] { theirs, old, visitors })
            await FluentActions.Awaiting(() => SendAsync(chat.Id, "hi")).Should().ThrowAsync<NotFoundException>();
        // A visitor without a token reaches no chat, not even one of a person.
        await FluentActions.Awaiting(() => SendAsync(theirs.Id, "hi", guest: new SupportGuest(null, null))).Should().ThrowAsync<NotFoundException>();

        Guid full = await ChatAsync();
        for (int i = 0; i < SupportConversation.MaxMessages / 2; i++) await SendAsync(full, "hi");
        await FluentActions.Awaiting(() => SendAsync(full, "hi")).Should().ThrowAsync<BusinessRuleViolationException>();
    }

    // ── Pictures (17.3) ──────────────────────────────────────────────────────────

    private async Task<SupportScreenshot> PictureAsync(byte[] file, Guid? owner = null)
    {
        string key = $"{SupportScreenshots.Folder}/{Guid.NewGuid():N}.webp";
        _files[key] = file;
        SupportScreenshot row = SupportScreenshot.Create(owner ?? _me, null, FakeStorage.PrivateRef(key), Now.UtcDateTime);
        _db.SupportScreenshots.Add(row);
        await _db.SaveChangesAsync();
        return row;
    }

    private (string User, SupportPicture? Picture) AskedOnce()
    {
        object?[] asked = _model.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(ISupportModelClient.AskAsync)).GetArguments();
        return ((string)asked[1]!, (SupportPicture?)asked[2]);
    }

    [Fact]
    public async Task APicture_GoesToTheModelAfterTheChecks_AndIsUsedOnce()
    {
        byte[] file = TestPictures.WebP(1600, 900);
        SupportScreenshot row = await PictureAsync(file);
        Guid chat = await ChatAsync();

        (await SendAsync(chat, Question, picture: row.Id)).Outcome.Should().Be(SupportOutcomes.Answered);

        (string user, SupportPicture? picture) = AskedOnce();
        picture!.MediaType.Should().Be("image/webp");
        picture.Bytes.Should().Equal(file);
        user.Should().Contain("<picture>");
        List<SupportMessage> stored = await _db.SupportMessages.OrderBy(m => m.Number).ToListAsync();
        stored.Select(m => m.ScreenshotKey).Should().Equal(row.Id.ToString(), null);
        row.UsedInChatAt.Should().Be(Now.UtcDateTime);
        _log.Entries.Should().ContainSingle().Which.Message.Should().Contain("with a picture True").And.Contain("saw it True").And.NotContain("support-screenshots");
        await FluentActions.Awaiting(() => SendAsync(chat, Question, picture: row.Id)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task WithoutAPicture_NothingSaysThereIsOne()
    {
        await SendAsync(await ChatAsync(), Question);
        (string user, SupportPicture? picture) = AskedOnce();
        picture.Should().BeNull();
        user.Should().NotContain("<picture>");
    }

    [Fact]
    public async Task AFileThatIsNoPicture_OrSomeoneElses_StopsTheMessage_BeforeAnythingIsAskedOrStored()
    {
        Guid chat = await ChatAsync();
        SupportScreenshot bad = await PictureAsync("<html>"u8.ToArray());
        await FluentActions.Awaiting(() => SendAsync(chat, Question, picture: bad.Id)).Should().ThrowAsync<BusinessRuleViolationException>();
        SupportScreenshot theirs = await PictureAsync(TestPictures.Png(10, 10), owner: Guid.NewGuid());
        await FluentActions.Awaiting(() => SendAsync(chat, Question, picture: theirs.Id)).Should().ThrowAsync<NotFoundException>();

        await NothingWasCountedOrSentAsync();
        _db.SupportMessages.Should().BeEmpty();
        _files.Should().ContainSingle("the bad file is gone, the other person's stays");
    }

    [Fact]
    public async Task AFixedReply_ComesWithAPictureToo_WithoutTheModelSeeingIt()
    {
        SupportScreenshot row = await PictureAsync(TestPictures.Png(10, 10));
        (await SendAsync(await ChatAsync(), "I'm calling a lawyer", picture: row.Id)).Outcome.Should().Be(SupportOutcomes.Escalated);
        await NothingWasCountedOrSentAsync();
        row.UsedInChatAt.Should().NotBeNull();
    }

    [Fact]
    public async Task AModelThatTakesNoPictures_IsAskedWithTheWordsOnly()
    {
        _model.TakesPictures.Returns(false);
        await SendAsync(await ChatAsync(), Question, picture: (await PictureAsync(TestPictures.Png(10, 10))).Id);
        (string user, SupportPicture? picture) = AskedOnce();
        picture.Should().BeNull();
        user.Should().NotContain("<picture>");
    }

    [Theory]
    [InlineData(true, true, true, true)]
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, false)]
    public async Task TheWindowIsTold_WhetherPicturesAreOn(bool pictures, bool guests, bool forPeople, bool forVisitors)
    {
        _settings = Settings(enabled: false, guests: guests, key: null, pictures: pictures);
        (await ConfigAsync(guest: false)).ScreenshotsEnabled.Should().Be(forPeople);
        (await ConfigAsync(guest: true)).ScreenshotsEnabled.Should().Be(forVisitors);
    }

    private Task<SupportConfigResponse> ConfigAsync(bool guest, DateTimeOffset? at = null) =>
        new GetSupportConfigHandler(new SupportAvailability(_settings, _figures, new FixedTimeProvider(at ?? Now)), _settings)
            .Handle(new GetSupportConfigQuery(guest), default);
}
