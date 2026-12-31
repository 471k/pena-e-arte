using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.UnitTests.Helpers;

public sealed class FakeDbContext(DbContextOptions<FakeDbContext> options)
    : DbContext(options), IAppDbContext
{
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<AppointmentAttachment> AppointmentAttachments => Set<AppointmentAttachment>();
    public DbSet<BookingDraft> BookingDrafts => Set<BookingDraft>();
    public DbSet<BookingDraftAttachment> BookingDraftAttachments => Set<BookingDraftAttachment>();
    public DbSet<DepositRule> DepositRules => Set<DepositRule>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientProfile> ClientProfiles => Set<ClientProfile>();
    public DbSet<TattooRecord> TattooRecords => Set<TattooRecord>();
    public DbSet<Artist> Artists => Set<Artist>();
    public DbSet<ArtistSchedule> ArtistSchedules => Set<ArtistSchedule>();
    public DbSet<ArtistTimeOff> ArtistTimeOffs => Set<ArtistTimeOff>();
    public DbSet<StudioClosure> StudioClosures => Set<StudioClosure>();
    public DbSet<StudioHours> StudioHours => Set<StudioHours>();
    public DbSet<StudioApiKey> StudioApiKeys => Set<StudioApiKey>();
    public DbSet<WebhookEndpoint> WebhookEndpoints => Set<WebhookEndpoint>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<PortfolioImage> PortfolioImages => Set<PortfolioImage>();
    public DbSet<Design> Designs => Set<Design>();
    public DbSet<DesignRevision> DesignRevisions => Set<DesignRevision>();
    public DbSet<DesignApproval> DesignApprovals => Set<DesignApproval>();
    public DbSet<DesignShareToken> DesignShareTokens => Set<DesignShareToken>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<SavedPaymentMethod> SavedPaymentMethods => Set<SavedPaymentMethod>();
    public DbSet<SessionSplit> SessionSplits => Set<SessionSplit>();
    public DbSet<IntakeForm> IntakeForms => Set<IntakeForm>();
    public DbSet<IntakeFormTemplate> IntakeFormTemplates => Set<IntakeFormTemplate>();
    public DbSet<BookingIntake> BookingIntakes => Set<BookingIntake>();
    public DbSet<ConsentForm> ConsentForms => Set<ConsentForm>();
    public DbSet<ConsentTemplate> ConsentTemplates => Set<ConsentTemplate>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<StudioNotificationPreference> StudioNotificationPreferences => Set<StudioNotificationPreference>();
    public DbSet<OwnerMonthlyReport> OwnerMonthlyReports => Set<OwnerMonthlyReport>();
    public DbSet<ClientNotificationPreference> ClientNotificationPreferences => Set<ClientNotificationPreference>();
    public DbSet<ManualReminder> ManualReminders => Set<ManualReminder>();
    public DbSet<Studio> Studios => Set<Studio>();
    public DbSet<Plan> Plans => Set<Plan>();
    public DbSet<PlanPrice> PlanPrices => Set<PlanPrice>();
    public DbSet<Subscription> Subscriptions => Set<Subscription>();
    public DbSet<SubscriptionInvoicePayment> SubscriptionInvoicePayments => Set<SubscriptionInvoicePayment>();
    public DbSet<SubscriptionRefund> SubscriptionRefunds => Set<SubscriptionRefund>();
    public DbSet<SubscriptionRevenueEvent> SubscriptionRevenueEvents => Set<SubscriptionRevenueEvent>();
    public DbSet<PokSubscriptionPlan> PokSubscriptionPlans => Set<PokSubscriptionPlan>();
    public DbSet<PokSubscriptionEvent> PokSubscriptionEvents => Set<PokSubscriptionEvent>();
    public DbSet<PokUpgrade> PokUpgrades => Set<PokUpgrade>();
    public DbSet<PokPeriodEndCharge> PokPeriodEndCharges => Set<PokPeriodEndCharge>();
    public DbSet<LaunchOfferStepUp> LaunchOfferStepUps => Set<LaunchOfferStepUp>();
    public DbSet<BackupObjectExpiry> BackupObjectExpiries => Set<BackupObjectExpiry>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<TwoStepSignIn> TwoStepSignIns => Set<TwoStepSignIn>();
    public DbSet<TwoStepRecoveryCode> TwoStepRecoveryCodes => Set<TwoStepRecoveryCode>();
    public DbSet<ReferralCode> ReferralCodes => Set<ReferralCode>();
    public DbSet<ReferralRedemption> ReferralRedemptions => Set<ReferralRedemption>();
    public DbSet<StudioJoinInvite> StudioJoinInvites => Set<StudioJoinInvite>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<SavedPortfolioImage> SavedPortfolioImages => Set<SavedPortfolioImage>();
    public DbSet<InstagramConnection> InstagramConnections => Set<InstagramConnection>();
    public DbSet<InstagramPost> InstagramPosts => Set<InstagramPost>();
    public DbSet<SocialAccountLink> SocialAccountLinks => Set<SocialAccountLink>();
    public DbSet<FeedbackReport> FeedbackReports => Set<FeedbackReport>();
    public DbSet<FeedbackMessage> FeedbackMessages => Set<FeedbackMessage>();
    public DbSet<HelpSearchLog> HelpSearchLogs => Set<HelpSearchLog>();
    public DbSet<UserOnboardingState> UserOnboardingStates => Set<UserOnboardingState>();
    public DbSet<NotificationSeenMarker> NotificationSeenMarkers => Set<NotificationSeenMarker>();
    public DbSet<PolicyNoticeReceipt> PolicyNoticeReceipts => Set<PolicyNoticeReceipt>();
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<TrafficEvent> TrafficEvents => Set<TrafficEvent>();
    public DbSet<TrafficDailyAggregate> TrafficDailyAggregates => Set<TrafficDailyAggregate>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<StudioBillingDetails> StudioBillingDetails => Set<StudioBillingDetails>();
    public DbSet<SupportArticle> SupportArticles => Set<SupportArticle>();
    public DbSet<SupportArticleSection> SupportArticleSections => Set<SupportArticleSection>();
    public DbSet<SupportConversation> SupportConversations => Set<SupportConversation>();
    public DbSet<SupportMessage> SupportMessages => Set<SupportMessage>();
    public DbSet<SupportScreenshot> SupportScreenshots => Set<SupportScreenshot>();
    public DbSet<SupportQuotaUsage> SupportQuotaUsages => Set<SupportQuotaUsage>();
    public DbSet<SupportDailyStat> SupportDailyStats => Set<SupportDailyStat>();
    public DbSet<SupportAdminAccessLog> SupportAdminAccessLogs => Set<SupportAdminAccessLog>();
    public DbSet<FiscalInvoiceRecord> FiscalInvoiceRecords => Set<FiscalInvoiceRecord>();
    public DbSet<StudioCredentialRef> StudioCredentialRefs => Set<StudioCredentialRef>();
    public DbSet<ConductReport> ConductReports => Set<ConductReport>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<ChatMessagePhoto> ChatMessagePhotos => Set<ChatMessagePhoto>();
    public DbSet<ConversationState> ConversationStates => Set<ConversationState>();
    public DbSet<SavedReply> SavedReplies => Set<SavedReply>();
    public DbSet<ClientNote> ClientNotes => Set<ClientNote>();
    public DbSet<Waitlist> WaitlistEntries => Set<Waitlist>();
    public DbSet<BoothRentSchedule> BoothRentSchedules => Set<BoothRentSchedule>();
    public DbSet<BoothRentCharge> BoothRentCharges => Set<BoothRentCharge>();
    public DbSet<GiftCard> GiftCards => Set<GiftCard>();
    public DbSet<Package> Packages => Set<Package>();
    public DbSet<PackagePurchase> PackagePurchases => Set<PackagePurchase>();
    public DbSet<ClientReferralCode> ClientReferralCodes => Set<ClientReferralCode>();
    public DbSet<ClientReferralRedemption> ClientReferralRedemptions => Set<ClientReferralRedemption>();
    public DbSet<ClientReferralReward> ClientReferralRewards => Set<ClientReferralReward>();
    public DbSet<Campaign> Campaigns => Set<Campaign>();
    public DbSet<CampaignRecipient> CampaignRecipients => Set<CampaignRecipient>();
    public DbSet<ImpersonationSession> ImpersonationSessions => Set<ImpersonationSession>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TwoStepSignIn>().HasKey(t => t.UserId);
        modelBuilder.Entity<SupportArticleAudience>().HasKey(a => new { a.ArticleId, a.Audience });
        modelBuilder.Entity<SupportQuotaUsage>().HasKey(q => new { q.PoolKey, q.Period });
        modelBuilder.Entity<SupportDailyStat>().HasKey(d => new { d.Date, d.Audience });
        modelBuilder.Entity<SupportConversation>().HasMany(c => c.Messages).WithOne().HasForeignKey(m => m.ConversationId);

        modelBuilder.Entity<Waitlist>()
            .HasOne(w => w.Artist)
            .WithMany()
            .HasForeignKey(w => w.ArtistId)
            .IsRequired(false);

        modelBuilder.Entity<Waitlist>()
            .HasOne(w => w.Client)
            .WithMany()
            .HasForeignKey(w => w.ClientId)
            .IsRequired(false);

        modelBuilder.Entity<BoothRentSchedule>()
            .HasOne(s => s.Artist)
            .WithMany()
            .HasForeignKey(s => s.ArtistId);

        modelBuilder.Entity<BoothRentCharge>()
            .HasOne(c => c.Artist)
            .WithMany()
            .HasForeignKey(c => c.ArtistId);

        modelBuilder.Entity<BoothRentCharge>()
            .HasOne(c => c.Schedule)
            .WithMany(s => s.Charges)
            .HasForeignKey(c => c.BoothRentScheduleId);

        modelBuilder.Entity<PackagePurchase>()
            .HasOne(p => p.Package)
            .WithMany()
            .HasForeignKey(p => p.PackageId);

        modelBuilder.Entity<PackagePurchase>()
            .HasOne(p => p.Client)
            .WithMany()
            .HasForeignKey(p => p.ClientId);

        modelBuilder.Entity<Studio>()
            .HasOne(s => s.Subscription)
            .WithOne(sub => sub.Studio)
            .HasForeignKey<Subscription>(sub => sub.StudioId);

        modelBuilder.Entity<DesignRevision>()
            .HasOne(r => r.Approval)
            .WithOne(a => a.DesignRevision)
            .HasForeignKey<DesignApproval>(a => a.DesignRevisionId);

        modelBuilder.Entity<DesignShareToken>()
            .HasOne(t => t.DesignRevision)
            .WithMany()
            .HasForeignKey(t => t.DesignRevisionId);

        modelBuilder.Entity<ClientProfile>()
            .HasOne(cp => cp.Client)
            .WithOne(c => c.Profile)
            .HasForeignKey<ClientProfile>(cp => cp.ClientId);

        modelBuilder.Entity<ClientProfile>()
            .OwnsOne(cp => cp.BodyMap);

        modelBuilder.Entity<BookingIntake>()
            .HasOne(i => i.Appointment)
            .WithOne(a => a.Intake)
            .HasForeignKey<BookingIntake>(i => i.AppointmentId);

        modelBuilder.Entity<BookingIntake>()
            .OwnsOne(i => i.DesiredPlacement);

        modelBuilder.Entity<ReferralCode>()
            .HasOne(r => r.Studio)
            .WithMany()
            .HasForeignKey(r => r.StudioId);

        modelBuilder.Entity<StudioJoinInvite>()
            .HasOne(i => i.Studio)
            .WithMany()
            .HasForeignKey(i => i.StudioId);

        modelBuilder.Entity<ReferralCode>()
            .HasMany(r => r.Redemptions)
            .WithOne()
            .HasForeignKey(rr => rr.ReferralCodeId);

        modelBuilder.Entity<PortfolioImage>()
            .HasOne(p => p.Artist)
            .WithMany(a => a.Portfolio)
            .HasForeignKey(p => p.ArtistId);

        modelBuilder.Entity<Review>()
            .HasOne<PortfolioImage>()
            .WithMany()
            .HasForeignKey(r => r.PortfolioImageId)
            .IsRequired(false);

        modelBuilder.Entity<Review>()
            .HasOne<Appointment>()
            .WithMany()
            .HasForeignKey(r => r.AppointmentId)
            .IsRequired(false);

        modelBuilder.Entity<SavedPortfolioImage>()
            .HasOne(s => s.PortfolioImage)
            .WithMany()
            .HasForeignKey(s => s.PortfolioImageId);

        modelBuilder.Entity<InstagramConnection>()
            .HasOne(c => c.Artist)
            .WithMany()
            .HasForeignKey(c => c.ArtistId);

        modelBuilder.Entity<InstagramPost>()
            .HasOne(p => p.Artist)
            .WithMany()
            .HasForeignKey(p => p.ArtistId);

        modelBuilder.Entity<FeedbackReport>()
            .HasMany(r => r.Messages)
            .WithOne()
            .HasForeignKey(m => m.FeedbackReportId);
        modelBuilder.Entity<FeedbackReport>().HasMany(r => r.ChatReads).WithOne().HasForeignKey(l => l.FeedbackReportId);

        modelBuilder.Entity<Appointment>()
            .HasMany(a => a.Attachments)
            .WithOne(a => a.Appointment)
            .HasForeignKey(a => a.AppointmentId);

        modelBuilder.Entity<Conversation>()
            .HasMany(c => c.Messages)
            .WithOne()
            .HasForeignKey(m => m.ConversationId);
    }

    // The InMemory provider has no transactions or row locks, so the booking claim is a no-op here.
    // Unit tests cover the booking logic; the real lock (AppDbContext) is exercised against MySQL by
    // the integration suite's concurrency tests (BookingRaceIntegrationTests).
    public Task<IBookingClaim> ClaimArtistForBookingAsync(Guid studioId, Guid artistId, CancellationToken ct) =>
        Task.FromResult<IBookingClaim>(new NoOpBookingClaim());

    public Task<IBookingClaim> ClaimSubscriptionAsync(Guid studioId, CancellationToken ct) =>
        Task.FromResult<IBookingClaim>(new NoOpBookingClaim());

    private sealed class NoOpBookingClaim : IBookingClaim
    {
        public Task CommitAsync(CancellationToken ct) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    public static FakeDbContext Create() => Create(Guid.NewGuid().ToString());

    public static FakeDbContext Create(string databaseName) =>
        new(new DbContextOptionsBuilder<FakeDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options);

    /// <summary>A fresh database whose saves pass through <paramref name="interceptors"/> (a simulated failure).</summary>
    public static FakeDbContext CreateWith(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<FakeDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .AddInterceptors(interceptors)
            .Options);
}
