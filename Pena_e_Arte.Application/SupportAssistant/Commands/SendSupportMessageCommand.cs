using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SupportAssistant.Commands;

/// <summary>One message to the assistant, and its answer.</summary>
/// <param name="Guest">Null for a signed-in person.</param>
/// <param name="ScreenshotId">A picture that goes with the message.</param>
public record SendSupportMessageCommand(Guid ConversationId, string Text, string? Route, SupportGuest? Guest, Guid? ScreenshotId = null)
    : IRequest<SupportMessageResponse>;

/// <summary>
/// The order matters. Words first: a serious message, "are you a person?", "let me talk to someone", yes and small talk get
/// a fixed reply and never reach the model. Then the articles; no article, no answer. Only then is a place counted and the
/// model asked, and what it says is checked before anyone sees it.
/// </summary>
public class SendSupportMessageHandler(
    IAppDbContext db,
    ICurrentUser user,
    ICurrentTenant tenant,
    SupportAvailability availability,
    SupportRules rules,
    SupportRetrieval retrieval,
    ISupportContent content,
    ISupportSettings settings,
    ISupportQuota quota,
    ISupportModelClient model,
    ISupportFigures figures,
    SupportScreenshots screenshots,
    TimeProvider clock,
    ILogger<SendSupportMessageHandler> logger)
    : IRequestHandler<SendSupportMessageCommand, SupportMessageResponse>
{
    public const string ChatIsFull = "This chat is full. Start a new one to keep going.";

    public async Task<SupportMessageResponse> Handle(SendSupportMessageCommand command, CancellationToken ct)
    {
        availability.RequireSwitchedOn(isGuest: command.Guest is not null);
        SupportCaller caller = SupportCaller.Of(command.Guest, user, tenant);
        DateTime askedAt = clock.GetUtcNow().UtcDateTime;

        if (!await db.SupportConversations.Of(caller, askedAt).AnyAsync(c => c.Id == command.ConversationId, ct))
            throw new NotFoundException(nameof(SupportConversation), command.ConversationId);
        List<SupportMessage> history = await db.SupportMessages.AsNoTracking()
            .Where(m => m.ConversationId == command.ConversationId)
            .OrderBy(m => m.Number).ThenBy(m => m.CreatedAt)
            .ToListAsync(ct);
        if (history.Count + 2 > SupportConversation.MaxMessages) throw new BusinessRuleViolationException(ChatIsFull);

        // Looked at before anything is answered, whoever answers: a file that is no picture never stays with a message.
        SupportScreenshot? screenshot = command.ScreenshotId is Guid id ? await screenshots.FindForChatAsync(id, caller, ct) : null;
        SupportPicture? picture = screenshot is null ? null : await screenshots.OpenAsync(screenshot, ct);

        string text = command.Text.Trim();
        string? route = SupportPagePattern.Clean(command.Route);
        IReadOnlyList<SupportMatch> serious = rules.Serious(text);
        Answer answer = FixedAnswer(text, serious, caller, history) ?? await FromArticlesAsync(text, route, caller, history, picture, ct);
        if (answer.Reply is string reply && SupportReplies.CanOfferStudio(content, reply) && await CanTellStudioAsync(answer, caller, history, ct))
            answer = answer with { Blocks = SupportBlocks.FromText(SupportReplies.Text(content, reply, offerStudio: true)), OffersStudio = true };

        // From here on nothing stops half way: the answer may be paid for already, so it is stored and counted even if the
        // person has left the page.
        return await SaveAsync(command.ConversationId, text, route, answer, history.Count, caller, screenshot, askedAt);
    }

    /// <summary>Steps 2 to 7: what words alone decide. Null for a question for the articles.</summary>
    private Answer? FixedAnswer(string text, IReadOnlyList<SupportMatch> serious, SupportCaller caller, List<SupportMessage> history)
    {
        if (serious.Count > 0)
            return Fixed(serious[0].Reply, SupportOutcomes.Escalated, handoff: true) with { Topics = serious.Select(m => m.Topic).ToList() };

        bool asksForAPerson = rules.AsksForAPerson(text);
        if (rules.AsksWhetherAPerson(text))
            return Fixed(SupportReplies.Identity, asksForAPerson ? SupportOutcomes.Escalated : SupportOutcomes.FixedReply, asksForAPerson);
        if (asksForAPerson)
            return Fixed(SupportReplies.Handoff, SupportOutcomes.Escalated, handoff: true);

        // "Ok" is a yes only when there is an offer to say yes to; otherwise it is small talk.
        SupportMessage? last = history.LastOrDefault(m => m.Sender == SupportMessage.FromAssistant);
        if (rules.IsYes(text) && last?.SuggestedRoute is not null)
            return Fixed(SupportReplies.ShowMe, SupportOutcomes.FixedReply, handoff: false)
                with
            { SuggestedRoute = last.SuggestedRoute, SuggestedTarget = last.SuggestedTarget };
        if (rules.IsYes(text) && last?.Handoff == true)
            return Fixed(SupportReplies.Handoff, SupportOutcomes.Escalated, handoff: true);

        if (rules.SmallTalk(text) is string smallTalk)
            return Fixed(smallTalk, SupportOutcomes.FixedReply, handoff: false);

        // Refunds, deposits and age: a person for clients and visitors, the articles for everyone who works here (P16).
        return caller.IsOnlyClientOrGuest && rules.Policy(text) is SupportMatch policy
            ? Fixed(policy.Reply, SupportOutcomes.Escalated, handoff: true) with { Topics = [policy.Topic] }
            : null;
    }

    /// <summary>"Want me to let your studio know as well?" is asked only where a yes really reaches the studio: a client who is in
    /// one, with an owner who can be written to, and nothing said in the chat that keeps a request away from the studio.</summary>
    private async Task<bool> CanTellStudioAsync(Answer answer, SupportCaller caller, List<SupportMessage> history, CancellationToken ct)
    {
        if (caller.StudioId is not Guid studioId || !caller.IsOnlyClientOrGuest) return false;
        IEnumerable<string> topics = history.Where(m => m.SensitiveCategory is not null).SelectMany(m => m.SensitiveCategory!.Split(','));
        if (answer.Topics.Concat(topics).Any(rules.IsTeamOnlyTopic)) return false;
        return await db.Studios.AnyAsync(s => s.Id == studioId && s.OwnerEmail != "", ct);
    }

    /// <summary>Steps 8 to 11.</summary>
    private async Task<Answer> FromArticlesAsync(
        string text, string? route, SupportCaller caller, List<SupportMessage> history, SupportPicture? picture, CancellationToken ct)
    {
        IReadOnlyList<SupportSection> sections = await retrieval.FindAsync(text, history, route, caller.Audiences, ct);
        if (sections.Count == 0) return Fixed(SupportReplies.NoAnswer, SupportOutcomes.NoAnswer, handoff: true);

        SupportQuotaPlace place = await availability.StateAsync(caller.IsGuest, ct) switch
        {
            SupportState.On => await quota.TakeAsync(caller),
            SupportState.Paused when !caller.IsGuest => SupportQuotaPlace.None(SupportQuotaPlace.FullForEveryone),
            // Visitors, and the moment in which somebody switches it off: that has nothing to do with "this month".
            _ => SupportQuotaPlace.None(SupportQuotaPlace.FullForGuests),
        };
        if (place.Full is not null) return Fixed(place.Full, SupportOutcomes.QuotaBlocked, handoff: true);

        SupportPicture? shown = picture is { Bytes.Length: > 0 } && model.TakesPictures ? picture : null;
        long started = clock.GetTimestamp();
        SupportModelReply reply;
        try
        {
            reply = await model.AskAsync(
                SupportPrompt.System(content),
                SupportPrompt.User(sections, caller.IsAdmin ? [SupportAudiences.Admin] : caller.Audiences, route, history, text, withPicture: shown is not null),
                shown);
        }
        catch
        {
            await quota.GiveBackAsync(place);
            throw;
        }

        int latency = (int)clock.GetElapsedTime(started).TotalMilliseconds;
        if (!reply.Arrived)
        {
            await quota.GiveBackAsync(place);
            return Fixed(SupportReplies.Error, SupportOutcomes.NoAnswer, handoff: true) with { Called = true, Failed = true, LatencyMs = latency };
        }

        SupportCheckedAnswer? good = SupportAnswerCheck.Read(reply.Text, sections, content.BlockedWords);
        SupportMatch? group = rules.Named(good?.Outcome, caller.IsOnlyClientOrGuest);
        Answer answer = good?.Outcome switch
        {
            _ when group is not null => Fixed(group.Reply, SupportOutcomes.Escalated, handoff: true) with { Topics = [group.Topic] },
            SupportOutcomes.Answered => new Answer(SupportOutcomes.Answered, null, good.Blocks, Handoff: false)
            {
                Cited = good.Cited,
                SuggestedRoute = good.SuggestedRoute,
                SuggestedTarget = good.SuggestedTarget,
            },
            SupportOutcomes.Escalated or SupportRules.PolicyTopic => Fixed(SupportReplies.Escalate, SupportOutcomes.Escalated, handoff: true),
            SupportPrompt.AsksWhoAnswers => Fixed(SupportReplies.Identity, SupportOutcomes.FixedReply, handoff: false),
            _ => Fixed(SupportReplies.NoAnswer, SupportOutcomes.NoAnswer, handoff: true) with { Unusable = good is null },
        };
        return answer with { Called = true, SawPicture = shown is not null, Tokens = reply.Tokens, LatencyMs = latency };
    }

    private async Task<SupportMessageResponse> SaveAsync(
        Guid chatId, string text, string? route, Answer answer, int messagesBefore, SupportCaller caller, SupportScreenshot? screenshot,
        DateTime askedAt)
    {
        DateTime answeredAt = clock.GetUtcNow().UtcDateTime;
        SupportMessage question = new()
        {
            ConversationId = chatId,
            Number = messagesBefore + 1,
            Sender = SupportMessage.FromPerson,
            Text = text,
            Route = route,
            ScreenshotKey = screenshot?.Id.ToString(),
            CreatedAt = askedAt,
            ExpiresAt = askedAt + SupportConversation.KeepFor,
        };
        SupportMessage reply = new()
        {
            ConversationId = chatId,
            Number = messagesBefore + 2,
            Sender = SupportMessage.FromAssistant,
            Text = SupportBlocks.ToText(answer.Blocks),
            Outcome = answer.Outcome,
            SensitiveCategory = answer.Topics.Count == 0 ? null : string.Join(',', answer.Topics),
            CitedSectionIds = answer.Cited.Select(s => s.Id).ToList(),
            Route = route,
            SuggestedRoute = answer.SuggestedRoute,
            SuggestedTarget = answer.SuggestedTarget,
            Handoff = answer.Handoff,
            PromptVersion = answer.Called ? SupportPrompt.Version : null,
            InputTokens = answer.Tokens.Input + answer.Tokens.CacheRead + answer.Tokens.CacheWrite,
            OutputTokens = answer.Tokens.Output,
            LatencyMs = answer.LatencyMs,
            CreatedAt = answeredAt,
            ExpiresAt = answeredAt + SupportConversation.KeepFor,
        };
        // The money first: if the chat was deleted meanwhile, saving it fails, and the call was still paid for.
        await figures.AddAsync(DateOnly.FromDateTime(answeredAt), caller.MainAudience, FiguresOf(answer), CancellationToken.None);
        db.SupportMessages.AddRange(question, reply);
        screenshot?.UseInChat(answeredAt);
        await db.SaveChangesAsync(CancellationToken.None);

        // Never the text, the articles or the kind of a serious message.
        logger.LogInformation(
            "Support message: {Outcome} (reply {Reply}) for {Audience}, tenant_id {tenant_id}, user_id {user_id}, visitor {VisitorSession}, " +
            "with a picture {HasPicture}, model called {ModelCalled}, saw it {SawPicture}, call failed {CallFailed}, answer unusable {AnswerUnusable}, " +
            "tokens in {InputTokens} (cached {CachedTokens}) " +
            "out {OutputTokens}, {LatencyMs} ms, prompt {PromptVersion}",
            answer.Outcome, answer.Topics.Count > 0 ? "sensitive" : answer.Reply ?? "from articles", caller.MainAudience, caller.StudioId,
            caller.UserId, caller.GuestSessionHash?[..12], screenshot is not null, answer.Called, answer.SawPicture, answer.Failed, answer.Unusable, reply.InputTokens,
            answer.Tokens.CacheRead, reply.OutputTokens, answer.LatencyMs, SupportPrompt.Version);

        return new SupportMessageResponse(
            reply.Id, answer.Outcome, answer.Reply, answer.Blocks,
            answer.Cited.DistinctBy(s => s.ArticleId).Select(s => new SupportSourceResponse(s.Slug, s.Title)).ToList(),
            answer.SuggestedRoute, answer.SuggestedTarget, answer.Handoff, answer.Topics.Any(rules.IsTeamOnlyTopic), answer.OffersStudio,
            reply.CreatedAt);
    }

    private SupportFigureChange FiguresOf(Answer answer) => new()
    {
        Answered = answer.Outcome == SupportOutcomes.Answered ? 1 : 0,
        NoAnswer = answer.Outcome == SupportOutcomes.NoAnswer ? 1 : 0,
        Escalated = answer.Outcome == SupportOutcomes.Escalated ? 1 : 0,
        QuotaBlocked = answer.Outcome == SupportOutcomes.QuotaBlocked ? 1 : 0,
        FixedReplies = answer.Outcome == SupportOutcomes.FixedReply ? 1 : 0,
        ModelCalls = answer.Called ? 1 : 0,
        FailedCalls = answer.Failed ? 1 : 0,
        Tokens = answer.Tokens,
        CostUsd = settings.CostOf(answer.Tokens),
    };

    private Answer Fixed(string reply, string outcome, bool handoff) =>
        new(outcome, reply, SupportBlocks.FromText(SupportReplies.Text(content, reply)), handoff);

    private sealed record Answer(string Outcome, string? Reply, IReadOnlyList<SupportBlock> Blocks, bool Handoff)
    {
        public IReadOnlyList<string> Topics { get; init; } = [];
        public IReadOnlyList<SupportSection> Cited { get; init; } = [];
        public string? SuggestedRoute { get; init; }
        public string? SuggestedTarget { get; init; }
        public bool OffersStudio { get; init; }
        public bool Called { get; init; }
        public bool SawPicture { get; init; }
        public bool Failed { get; init; }
        public bool Unusable { get; init; }
        public SupportTokens Tokens { get; init; } = SupportTokens.None;
        public int LatencyMs { get; init; }
    }
}
