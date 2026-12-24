using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <summary>A signed-in person asks for a person (SUPPORT-ASSISTANT 17.1). Works whether the assistant is on or off.</summary>
/// <param name="Reader">Who they picked, a <see cref="SupportRoute"/>. The server decides (<see cref="SupportRequestRouting"/>).</param>
/// <param name="StudioId">Only from someone who is in no studio right now: which of theirs they mean.</param>
/// <param name="ConversationId">The chat with the assistant it comes from.</param>
/// <param name="ScreenshotIds">Pictures that go with it. The request gets copies of its own.</param>
public record SendSupportRequestCommand(
    string Text, string Category, string Reader, bool AboutStudioOwner, Guid? StudioId, Guid? ConversationId,
    IReadOnlyList<Guid>? ScreenshotIds = null)
    : IRequest<SupportRequestSentResponse>;

public class SendSupportRequestHandler(
    IAppDbContext db,
    ICurrentUser user,
    ICurrentTenant tenant,
    SupportRules rules,
    SupportScreenshots screenshots,
    INotificationService notifications,
    IAppSettings appSettings,
    TimeProvider clock,
    ILogger<SendSupportRequestHandler> logger)
    : IRequestHandler<SendSupportRequestCommand, SupportRequestSentResponse>
{
    public async Task<SupportRequestSentResponse> Handle(SendSupportRequestCommand command, CancellationToken ct)
    {
        Studio? studio = await StudioOfAsync(command.StudioId, ct);
        bool isForTheTeamOnly = rules.IsTeamOnly(command.Text);
        if (command.ConversationId is Guid chatId)
            isForTheTeamOnly |= await SupportRequestChat.IsForTheTeamOnlyAsync(
                db, rules, SupportCaller.SignedIn(user, tenant), chatId, clock.GetUtcNow().UtcDateTime, ct);

        SupportRoute route = SupportRequestRouting.Decide(
            isGuest: false,
            isForTheTeamOnly,
            // A studio nobody can be reached at reads nothing.
            pickedStudio: Is(command.Reader, SupportRoute.StudioOwner) && !string.IsNullOrWhiteSpace(studio?.OwnerEmail),
            isAboutTheOwner: command.AboutStudioOwner,
            isTheOwner: IsOwnerOf(studio));

        List<string> pictures = await screenshots.CopyToRequestAsync(command.ScreenshotIds ?? [], SupportCaller.SignedIn(user, tenant), ct);
        FeedbackReport report = FeedbackReport.CreateFromAssistant(
            user.UserId, user.Role, studio?.Id, studio?.Name, command.Text,
            Enum.Parse<SupportCategory>(command.Category, ignoreCase: true), route, command.AboutStudioOwner, command.ConversationId, pictures);
        await SupportRequestNotifier.SaveAndTellReaderAsync(
            db, notifications, appSettings, clock, report, studio?.OwnerEmail, logger, ct, screenshots);

        return new SupportRequestSentResponse(report.Id, SupportReference.For(report.Id), report.RoutedTo.ToString());
    }

    /// <summary>The studio they are in, or the one of theirs they named. Null for someone without one.</summary>
    private async Task<Studio?> StudioOfAsync(Guid? named, CancellationToken ct)
    {
        Guid? current = tenant.StudioId == Guid.Empty ? null : tenant.StudioId;
        if (named is Guid id && id != current)
        {
            // Usage #29 of IgnoreQueryFilters: the person's own client records, in every studio they belong to.
            bool isTheirs = current is null && (await db.FindAllClientRecordsForUserAsync(user.UserId, ct)).Any(c => c.StudioId == id);
            if (!isTheirs) throw new NotFoundException(nameof(Studio), id);
            current = id;
        }
        return current is null ? null : await db.Studios.FirstOrDefaultAsync(s => s.Id == current, ct);
    }

    private bool IsOwnerOf(Studio? studio) =>
        string.Equals(user.Role, "owner", StringComparison.OrdinalIgnoreCase)
        || (studio is not null && string.Equals(studio.OwnerEmail, user.Email, StringComparison.OrdinalIgnoreCase));

    private static bool Is(string reader, SupportRoute route) => string.Equals(reader, route.ToString(), StringComparison.OrdinalIgnoreCase);
}
