using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Persistence;

public interface IAppDbContext
{
    // Tenant-scoped
    DbSet<Appointment> Appointments { get; }
    DbSet<AppointmentAttachment> AppointmentAttachments { get; }
    DbSet<BookingDraft> BookingDrafts { get; }
    DbSet<BookingDraftAttachment> BookingDraftAttachments { get; }
    DbSet<DepositRule> DepositRules { get; }
    DbSet<Service> Services { get; }
    DbSet<PromoCode> PromoCodes { get; }
    DbSet<Client> Clients { get; }
    DbSet<ClientProfile> ClientProfiles { get; }
    DbSet<TattooRecord> TattooRecords { get; }
    DbSet<Artist> Artists { get; }
    DbSet<ArtistSchedule> ArtistSchedules { get; }
    DbSet<ArtistTimeOff> ArtistTimeOffs { get; }
    DbSet<StudioClosure> StudioClosures { get; }
    DbSet<StudioHours> StudioHours { get; }
    DbSet<StudioApiKey> StudioApiKeys { get; }
    DbSet<WebhookEndpoint> WebhookEndpoints { get; }
    DbSet<WebhookDelivery> WebhookDeliveries { get; }
    DbSet<PortfolioImage> PortfolioImages { get; }
    DbSet<Design> Designs { get; }
    DbSet<DesignRevision> DesignRevisions { get; }
    DbSet<DesignApproval> DesignApprovals { get; }
    DbSet<DesignShareToken> DesignShareTokens { get; }
    DbSet<Payment> Payments { get; }
    DbSet<SavedPaymentMethod> SavedPaymentMethods { get; }
    DbSet<SessionSplit> SessionSplits { get; }
    DbSet<IntakeForm> IntakeForms { get; }
    DbSet<IntakeFormTemplate> IntakeFormTemplates { get; }
    DbSet<BookingIntake> BookingIntakes { get; }
    DbSet<ConsentForm> ConsentForms { get; }
    DbSet<ConsentTemplate> ConsentTemplates { get; }
    DbSet<NotificationLog> NotificationLogs { get; }
    DbSet<StudioNotificationPreference> StudioNotificationPreferences { get; }
    DbSet<OwnerMonthlyReport> OwnerMonthlyReports { get; }
    DbSet<ClientNotificationPreference> ClientNotificationPreferences { get; }
    DbSet<ManualReminder> ManualReminders { get; }
    DbSet<Conversation> Conversations { get; }
    DbSet<ChatMessage> ChatMessages { get; }
    DbSet<ChatMessagePhoto> ChatMessagePhotos { get; }
    DbSet<ConversationState> ConversationStates { get; }
    DbSet<SavedReply> SavedReplies { get; }
    DbSet<ClientNote> ClientNotes { get; }
    DbSet<Waitlist> WaitlistEntries { get; }
    DbSet<BoothRentSchedule> BoothRentSchedules { get; }
    DbSet<BoothRentCharge> BoothRentCharges { get; }
    DbSet<GiftCard> GiftCards { get; }
    DbSet<Package> Packages { get; }
    DbSet<PackagePurchase> PackagePurchases { get; }
    DbSet<ClientReferralCode> ClientReferralCodes { get; }
    DbSet<ClientReferralRedemption> ClientReferralRedemptions { get; }
    DbSet<ClientReferralReward> ClientReferralRewards { get; }
    DbSet<Campaign> Campaigns { get; }
    DbSet<CampaignRecipient> CampaignRecipients { get; }
    DbSet<ImpersonationSession> ImpersonationSessions { get; }

    // Admin-level
    DbSet<Studio> Studios { get; }
    DbSet<Plan> Plans { get; }
    DbSet<PlanPrice> PlanPrices { get; }
    DbSet<Subscription> Subscriptions { get; }
    DbSet<SubscriptionInvoicePayment> SubscriptionInvoicePayments { get; }
    DbSet<SubscriptionRefund> SubscriptionRefunds { get; }
    DbSet<SubscriptionRevenueEvent> SubscriptionRevenueEvents { get; }
    DbSet<FiscalInvoiceRecord> FiscalInvoiceRecords { get; }
    DbSet<PokSubscriptionPlan> PokSubscriptionPlans { get; }
    DbSet<PokSubscriptionEvent> PokSubscriptionEvents { get; }
    DbSet<PokUpgrade> PokUpgrades { get; }
    DbSet<PokPeriodEndCharge> PokPeriodEndCharges { get; }
    DbSet<LaunchOfferStepUp> LaunchOfferStepUps { get; }
    DbSet<BackupObjectExpiry> BackupObjectExpiries { get; }
    DbSet<UserSession> UserSessions { get; }
    DbSet<TwoStepSignIn> TwoStepSignIns { get; }
    DbSet<TwoStepRecoveryCode> TwoStepRecoveryCodes { get; }
    DbSet<ReferralCode> ReferralCodes { get; }
    DbSet<ReferralRedemption> ReferralRedemptions { get; }

    // Solo-artist studio-join invites — no tenant filter (invited party is not yet a
    // member of the inviting studio's tenant; see AppDbContext)
    DbSet<StudioJoinInvite> StudioJoinInvites { get; }

    // Cross-tenant public data
    DbSet<Review> Reviews { get; }

    // User-saved portfolio images — cross-tenant (user may belong to any studio)
    DbSet<SavedPortfolioImage> SavedPortfolioImages { get; }

    // Instagram — artist-scoped, no tenant filter (see AppDbContext)
    DbSet<InstagramConnection> InstagramConnections { get; }
    DbSet<InstagramPost> InstagramPosts { get; }

    // Social verification — polymorphic subject (Artist or Studio), no tenant filter (see AppDbContext)
    DbSet<SocialAccountLink> SocialAccountLinks { get; }

    // Platform feedback — no tenant filter (admin reads across all studios)
    DbSet<FeedbackReport> FeedbackReports { get; }
    DbSet<FeedbackMessage> FeedbackMessages { get; }

    // Help search analytics — tenant-scoped write, admin reads cross-tenant via IgnoreQueryFilters
    DbSet<HelpSearchLog> HelpSearchLogs { get; }

    // Onboarding tour completion — per-user, cross-tenant, no tenant filter needed
    DbSet<UserOnboardingState> UserOnboardingStates { get; }

    // When a user last opened their notifications at a studio (RT3) — per-user, no tenant filter; read by own UserId
    DbSet<NotificationSeenMarker> NotificationSeenMarkers { get; }

    // Who was told about a change of a legal text (PRIVACY-NOTICE) — per-user, no tenant filter; read by own UserId
    // everywhere but the job that sends the emails and the admin's counts
    DbSet<PolicyNoticeReceipt> PolicyNoticeReceipts { get; }

    // Structured audit log — no tenant filter (StudioId nullable, platform-wide actions allowed)
    DbSet<AuditLogEntry> AuditLogEntries { get; }
    DbSet<StudioCredentialRef> StudioCredentialRefs { get; }

    // Trust & safety conduct reports — no tenant filter, same non-tenant shape as
    // Review/FeedbackReport/AuditLogEntry (see AppDbContext)
    DbSet<ConductReport> ConductReports { get; }

    // Traffic analytics — no tenant filter (StudioId nullable, admin-only cross-tenant reads)
    DbSet<TrafficEvent> TrafficEvents { get; }
    DbSet<TrafficDailyAggregate> TrafficDailyAggregates { get; }

    // Public reference data — no tenant filter (a central-bank rate belongs to no studio)
    DbSet<ExchangeRate> ExchangeRates { get; }

    // RUN17: the studio's business details for the tax invoice (tenant-filtered; the personal number is encrypted)
    DbSet<StudioBillingDetails> StudioBillingDetails { get; }

    // SUPPORT-ASSISTANT: articles, chats and figures (no tenant filter; a chat is read by its owner, see SupportChats.Of)
    DbSet<SupportArticle> SupportArticles { get; }
    DbSet<SupportArticleSection> SupportArticleSections { get; }
    DbSet<SupportConversation> SupportConversations { get; }
    DbSet<SupportMessage> SupportMessages { get; }
    DbSet<SupportScreenshot> SupportScreenshots { get; }
    DbSet<SupportQuotaUsage> SupportQuotaUsages { get; }
    DbSet<SupportDailyStat> SupportDailyStats { get; }
    DbSet<SupportAdminAccessLog> SupportAdminAccessLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// The authoritative double-booking guard. Opens a transaction and takes the artist's booking lock
    /// (a row lock on the artist), so for one artist only one booking at a time can run its
    /// overlap check and save; a concurrent one waits, then sees the first booking and gets
    /// SlotAlreadyBookedException. Call it before the overlap check, save inside it, then commit.
    /// Every path that puts an appointment into an artist's time uses it: CreateAppointmentCoreAsync
    /// (client/staff, guest and flash-catalog bookings), AssignAppointmentArtistCommand and
    /// RescheduleAppointmentCommand. ISlotLocker (Redis) stays in front only as a cheap first-line guard.
    /// The lookup is by explicit studio id, so it works on the anonymous guest path too.
    /// </summary>
    Task<IBookingClaim> ClaimArtistForBookingAsync(Guid studioId, Guid artistId, CancellationToken ct);

    /// <summary>
    /// The POK activation guard (W1 S2): opens a READ COMMITTED transaction and row-locks the studio's subscriptions
    /// row, so the return page and the webhook job can't both activate the same studio. Re-read the subscription
    /// after claiming (the lock makes the other path's committed change visible), save inside, then commit.
    /// Same mechanism as <see cref="ClaimArtistForBookingAsync"/>; the returned claim rolls back if not committed.
    /// </summary>
    Task<IBookingClaim> ClaimSubscriptionAsync(Guid studioId, CancellationToken ct);
}
