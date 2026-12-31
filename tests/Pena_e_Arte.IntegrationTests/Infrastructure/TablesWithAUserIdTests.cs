using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// EXPORT-WITHOUT-STUDIO (25 December 2026): "your account and everything in it are deleted right away" is only true while
/// every column with a person's id has a decided fate. A new one fails here until somebody decides: delete it in
/// <c>AccountWithoutStudioErasure</c>, or say below why it stays.
/// <para>Two hold a person's id under another name: <c>SupportQuotaUsage.PoolKey</c> (deleted with the account) and
/// <c>NotificationLog.RecipientId</c> (a client row's, an artist's or a studio's id, never the login's).</para>
/// </summary>
public class TablesWithAUserIdTests
{
    // Reads the model only: nothing connects.
    private const string UnusedConnectionString = "Server=localhost;Database=unused;User=unused;Password=unused;";

    private const string Deleted = "deleted with the account";
    private const string WithTheLogin = "deleted by IdentityService.DeleteUserAsync";
    private const string PersonRemoved = "the row stays without the person";
    private const string NeedsAClientRow = "only exists with a client row, so the ordinary erasure has it";
    private const string Staff = "an artist's, an owner's or an admin's: such an account never goes this way";
    private const string Kept = "kept on purpose: the id and nothing else, to show who did what";

    private static readonly Dictionary<string, string> Fates = new()
    {
        ["BookingDraft.UserId"] = Deleted,
        ["ClientNotificationPreference.UserId"] = Deleted,
        ["FeedbackMessage.AuthorUserId"] = Deleted,
        ["FeedbackReport.SubmitterUserId"] = Deleted,
        ["HelpSearchLog.UserId"] = Deleted,
        ["NotificationSeenMarker.UserId"] = Deleted,
        ["Review.AuthorUserId"] = Deleted,
        ["SavedPortfolioImage.UserId"] = Deleted,
        ["SupportConversation.UserId"] = Deleted,
        ["SupportScreenshot.UserId"] = Deleted,
        ["UserOnboardingState.UserId"] = Deleted,
        ["PolicyNoticeReceipt.UserId"] = WithTheLogin,
        ["UserSession.UserId"] = WithTheLogin,
        ["TwoStepSignIn.UserId"] = WithTheLogin,
        ["TwoStepRecoveryCode.UserId"] = WithTheLogin,
        ["TrafficEvent.UserId"] = PersonRemoved,
        ["AuditLogEntry.ActorUserId"] = Kept,
        ["ChatMessage.SenderUserId"] = NeedsAClientRow,
        ["Client.UserId"] = NeedsAClientRow,
        ["ConductReport.ReporterUserId"] = NeedsAClientRow,
        ["Conversation.LastMessageSenderUserId"] = NeedsAClientRow,
        ["Conversation.ParticipantAUserId"] = NeedsAClientRow,
        ["Conversation.ParticipantBUserId"] = NeedsAClientRow,
        ["ConversationState.UserId"] = NeedsAClientRow,
        ["Artist.UserId"] = Staff,
        ["ClientNote.AuthorUserId"] = Staff,
        ["DesignShareToken.CreatedByUserId"] = Staff,
        ["FeedbackReport.AssignedToUserId"] = Staff,
        ["FiscalInvoiceRecord.NeededChangedByUserId"] = Staff,
        ["FiscalInvoiceRecord.RecordedByUserId"] = Staff,
        ["ImpersonationSession.ActorUserId"] = Staff,
        ["InstagramConnection.InstagramUserId"] = Staff,
        ["Payment.CashConfirmedByUserId"] = Staff,
        ["PokPeriodEndCharge.RequestedByUserId"] = Staff,
        ["PokPeriodEndCharge.StoppedByUserId"] = Staff,
        ["PokUpgrade.RequestedByUserId"] = Staff,
        ["SavedReply.CreatedByUserId"] = Staff,
        ["SocialAccountLink.AlternateExternalUserId"] = Staff,
        ["SocialAccountLink.ExternalUserId"] = Staff,
        ["SubscriptionRefund.InitiatedByUserId"] = Staff,
        ["SubscriptionRefund.PaidByUserId"] = Staff,
        ["SupportAdminAccessLog.AdminUserId"] = Staff,
    };

    [Fact]
    public void EveryColumnWithAPersonsId_HasADecidedFate()
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(UnusedConnectionString)
            .Options;
        using AppDbContext context = new(options, new CurrentTenantService());

        // Identity's own tables hang on the login and go with it.
        List<string> columns = context.Model.GetEntityTypes()
            .Where(e => e.ClrType.Namespace == typeof(Pena_e_Arte.Domain.Entities.Client).Namespace)
            .SelectMany(e => e.GetProperties()
                .Where(p => p.Name.EndsWith("UserId", StringComparison.Ordinal))
                .Select(p => $"{e.ClrType.Name}.{p.Name}"))
            .Distinct().ToList();

        columns.Should().BeEquivalentTo(Fates.Keys);
    }
}
