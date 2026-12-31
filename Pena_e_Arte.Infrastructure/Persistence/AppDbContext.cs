using System.Data;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Persistence;

public class AppDbContext(
    DbContextOptions<AppDbContext> options,
    ICurrentTenant tenant) : IdentityDbContext<IdentityUser>(options), IAppDbContext, IDataProtectionKeyContext
{
    // --- Tenant-scoped ---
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

    // --- Admin-level (no tenant filter) ---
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

    // --- Solo-artist studio-join invites (no tenant filter — the invited party is not a
    //     member of the inviting studio's tenant until they accept; handlers resolve and
    //     verify both sides explicitly, see InviteSoloArtistToJoinCommand /
    //     AcceptStudioJoinInviteCommand) ---
    public DbSet<StudioJoinInvite> StudioJoinInvites => Set<StudioJoinInvite>();

    // --- Cross-tenant public data (no tenant filter) ---
    public DbSet<Review> Reviews => Set<Review>();

    // --- User-saved images (no tenant filter — user may save from any studio) ---
    public DbSet<SavedPortfolioImage> SavedPortfolioImages => Set<SavedPortfolioImage>();

    // --- Instagram (artist-scoped, no tenant filter — nightly sync job iterates all
    //     tenants; application handlers must verify ArtistId ownership via Artists) ---
    public DbSet<InstagramConnection> InstagramConnections => Set<InstagramConnection>();
    public DbSet<InstagramPost> InstagramPosts => Set<InstagramPost>();

    // --- Social verification (polymorphic Artist-or-Studio subject, no tenant filter —
    //     same documented exception as InstagramConnection above; handlers must filter
    //     by (SubjectType, SubjectId) and verify tenant ownership explicitly) ---
    public DbSet<SocialAccountLink> SocialAccountLinks => Set<SocialAccountLink>();

    // --- Platform feedback (no tenant filter — admin reads across all studios) ---
    public DbSet<FeedbackReport> FeedbackReports => Set<FeedbackReport>();
    public DbSet<FeedbackMessage> FeedbackMessages => Set<FeedbackMessage>();

    // --- Help search analytics (tenant-scoped write; admin aggregate read via IgnoreQueryFilters) ---
    public DbSet<HelpSearchLog> HelpSearchLogs => Set<HelpSearchLog>();

    // --- Onboarding tour completion (no tenant filter — per-user, cross-tenant) ---
    public DbSet<UserOnboardingState> UserOnboardingStates => Set<UserOnboardingState>();

    // --- Notifications last opened (RT3; no tenant filter — per-user, read by the caller's own UserId) ---
    public DbSet<NotificationSeenMarker> NotificationSeenMarkers => Set<NotificationSeenMarker>();

    // --- Policy notices (PRIVACY-NOTICE; no tenant filter — per-user, read by the caller's own UserId) ---
    public DbSet<PolicyNoticeReceipt> PolicyNoticeReceipts => Set<PolicyNoticeReceipt>();

    // --- Structured audit log (no tenant filter — StudioId nullable, platform-wide actions allowed) ---
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    public DbSet<StudioCredentialRef> StudioCredentialRefs => Set<StudioCredentialRef>();

    // --- Trust & safety conduct reports (no tenant filter — same non-tenant shape as
    //     Review/FeedbackReport/AuditLogEntry; target's studio is unrelated to the filing
    //     client's own current tenant) ---
    public DbSet<ConductReport> ConductReports => Set<ConductReport>();

    // --- Traffic analytics (no tenant filter — StudioId nullable, admin-only cross-tenant reads) ---
    public DbSet<TrafficEvent> TrafficEvents => Set<TrafficEvent>();
    public DbSet<TrafficDailyAggregate> TrafficDailyAggregates => Set<TrafficDailyAggregate>();

    // --- Public reference data (no tenant filter — a central-bank rate belongs to no studio) ---
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    // --- RUN17: business details for the tax invoice (tenant-filtered; see StudioBillingDetails) ---
    public DbSet<StudioBillingDetails> StudioBillingDetails => Set<StudioBillingDetails>();
    // --- RUN17: fiscal invoices to issue (platform scope, AdminOnly; no tenant filter, like the payments it records) ---
    public DbSet<FiscalInvoiceRecord> FiscalInvoiceRecords => Set<FiscalInvoiceRecord>();

    // --- SUPPORT-ASSISTANT: the assistant's articles, chats and figures (no tenant filter: articles are product text, a
    //     visitor's chat has no studio, and a person's chat is theirs in every studio. Every chat is read by its owner's
    //     UserId or session hash, see SupportChats.Of; the figures hold counts only) ---
    public DbSet<SupportArticle> SupportArticles => Set<SupportArticle>();
    public DbSet<SupportArticleSection> SupportArticleSections => Set<SupportArticleSection>();
    public DbSet<SupportConversation> SupportConversations => Set<SupportConversation>();
    public DbSet<SupportMessage> SupportMessages => Set<SupportMessage>();
    public DbSet<SupportScreenshot> SupportScreenshots => Set<SupportScreenshot>();
    public DbSet<SupportQuotaUsage> SupportQuotaUsages => Set<SupportQuotaUsage>();
    public DbSet<SupportDailyStat> SupportDailyStats => Set<SupportDailyStat>();
    public DbSet<SupportAdminAccessLog> SupportAdminAccessLogs => Set<SupportAdminAccessLog>();

    // --- ASP.NET Core Data Protection key ring (no tenant filter — shared by every API replica;
    //     see DataProtectionExtensions) ---
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    /// <summary>
    /// The per-artist booking lock (see IAppDbContext.ClaimArtistForBookingAsync): a READ COMMITTED
    /// transaction that starts with <c>SELECT ... FROM artists ... FOR UPDATE</c>, an InnoDB exclusive
    /// lock on that one artist row. A concurrent booking for the same artist blocks on the same row
    /// until this transaction commits or rolls back; READ COMMITTED means its overlap check then sees
    /// the row this one committed. Chosen over a gap-locking range read on appointments: InnoDB gap
    /// locks are mutually compatible, so two empty-window range reads both succeed and then deadlock
    /// on insert (one fails with error 1213 instead of SlotAlreadyBookedException), and a range read
    /// also gap-locks neighbouring non-overlapping slots. The artist row is one exact lock with no
    /// deadlock between two bookings. A unique index can't do this job: it would only catch an exact
    /// start-time duplicate, and MySQL has no partial index to leave cancelled appointments out.
    /// Raw SQL with explicit ids (not the Artists set) so no tenant query filter is involved — the
    /// anonymous guest path has no ambient tenant; studioId keeps it to the right studio.
    /// </summary>
    public async Task<IBookingClaim> ClaimArtistForBookingAsync(Guid studioId, Guid artistId, CancellationToken ct)
    {
        // Already inside a transaction (none of today's callers are): take the lock inside it and leave
        // committing to whoever opened it.
        bool ownsTransaction = Database.CurrentTransaction is null;
        IDbContextTransaction? transaction = ownsTransaction
            ? await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : null;

        try
        {
            string artist = artistId.ToString();
            string studio = studioId.ToString();
            await Database.ExecuteSqlAsync(
                $"SELECT `Id` FROM `artists` WHERE `Id` = {artist} AND `StudioId` = {studio} FOR UPDATE", ct);
        }
        catch
        {
            if (transaction is not null) await transaction.DisposeAsync();
            throw;
        }

        return new ArtistBookingClaim(transaction);
    }

    /// <summary>
    /// The POK activation lock (IAppDbContext.ClaimSubscriptionAsync): the same READ COMMITTED + <c>SELECT ... FOR UPDATE</c>
    /// as the artist booking lock, on the studio's one subscriptions row (unique StudioId). A concurrent activation of
    /// the same studio waits here, then re-reads the row and sees it already Active.
    /// </summary>
    public async Task<IBookingClaim> ClaimSubscriptionAsync(Guid studioId, CancellationToken ct)
    {
        bool ownsTransaction = Database.CurrentTransaction is null;
        IDbContextTransaction? transaction = ownsTransaction
            ? await Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
            : null;

        try
        {
            string studio = studioId.ToString();
            await Database.ExecuteSqlAsync($"SELECT `Id` FROM `subscriptions` WHERE `StudioId` = {studio} FOR UPDATE", ct);
        }
        catch
        {
            if (transaction is not null) await transaction.DisposeAsync();
            throw;
        }

        return new ArtistBookingClaim(transaction);
    }

    private sealed class ArtistBookingClaim(IDbContextTransaction? transaction) : IBookingClaim
    {
        private IDbContextTransaction? _transaction = transaction;

        public async Task CommitAsync(CancellationToken ct)
        {
            if (_transaction is null) return;
            await _transaction.CommitAsync(ct);
            await _transaction.DisposeAsync();
            _transaction = null;
        }

        // Not committed: rolls back (EF disposes an uncommitted transaction by rolling it back).
        public async ValueTask DisposeAsync()
        {
            if (_transaction is null) return;
            await _transaction.DisposeAsync();
            _transaction = null;
        }
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        base.ConfigureConventions(configurationBuilder);

        // See UtcDateTimeConverter — keeps API timestamps consistently UTC ('Z')
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcNullableDateTimeConverter>();
    }

    // PB8: every save goes through the revenue ledger's write-once rule (see RevenueLedgerIdempotency). It lives here,
    // not in an interceptor, because an interceptor cannot save again after a refused row and is missing from every
    // context built by hand. It costs nothing unless the unit of work holds a new ledger row.
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        await RevenueLedgerIdempotency.PrepareAsync(this, cancellationToken);

        while (true)
        {
            try
            {
                return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
            }
            catch (DbUpdateException refused) when (RevenueLedgerIdempotency.DropRefusedRow(this, refused))
            {
                // One row fewer each time round, so this ends.
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        RevenueLedgerIdempotency.Prepare(this);

        while (true)
        {
            try
            {
                return base.SaveChanges(acceptAllChangesOnSuccess);
            }
            catch (DbUpdateException refused) when (RevenueLedgerIdempotency.DropRefusedRow(this, refused))
            {
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        builder.Entity<Appointment>().HasQueryFilter(a => a.StudioId == tenant.StudioId && a.DeletedAt == null);
        builder.Entity<AppointmentAttachment>().HasQueryFilter(a => a.StudioId == tenant.StudioId && a.DeletedAt == null);
        builder.Entity<BookingDraft>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<BookingDraftAttachment>().HasQueryFilter(a => a.StudioId == tenant.StudioId && a.DeletedAt == null);
        builder.Entity<DepositRule>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<Service>().HasQueryFilter(s => s.StudioId == tenant.StudioId && s.DeletedAt == null);
        builder.Entity<PromoCode>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<Client>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<ClientProfile>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<TattooRecord>().HasQueryFilter(t => t.StudioId == tenant.StudioId && t.DeletedAt == null);
        builder.Entity<Artist>().HasQueryFilter(a => a.StudioId == tenant.StudioId && a.DeletedAt == null);
        builder.Entity<ArtistSchedule>().HasQueryFilter(s => s.StudioId == tenant.StudioId && s.DeletedAt == null);
        builder.Entity<ArtistTimeOff>().HasQueryFilter(t => t.StudioId == tenant.StudioId && t.DeletedAt == null);
        builder.Entity<StudioClosure>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<StudioHours>().HasQueryFilter(h => h.StudioId == tenant.StudioId && h.DeletedAt == null);
        builder.Entity<StudioApiKey>().HasQueryFilter(k => k.StudioId == tenant.StudioId && k.DeletedAt == null);
        builder.Entity<WebhookEndpoint>().HasQueryFilter(w => w.StudioId == tenant.StudioId && w.DeletedAt == null);
        builder.Entity<WebhookDelivery>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<PortfolioImage>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<Design>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<StudioBillingDetails>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<DesignRevision>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<DesignApproval>().HasQueryFilter(d => d.StudioId == tenant.StudioId && d.DeletedAt == null);
        builder.Entity<DesignShareToken>().HasQueryFilter(t => t.StudioId == tenant.StudioId && t.DeletedAt == null);
        builder.Entity<Payment>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<SavedPaymentMethod>().HasQueryFilter(s => s.StudioId == tenant.StudioId && s.DeletedAt == null);
        builder.Entity<SessionSplit>().HasQueryFilter(s => s.StudioId == tenant.StudioId && s.DeletedAt == null);
        builder.Entity<IntakeForm>().HasQueryFilter(i => i.StudioId == tenant.StudioId && i.DeletedAt == null);
        builder.Entity<IntakeFormTemplate>().HasQueryFilter(t => t.StudioId == tenant.StudioId && t.DeletedAt == null);
        builder.Entity<BookingIntake>().HasQueryFilter(i => i.StudioId == tenant.StudioId && i.DeletedAt == null);
        builder.Entity<ConsentForm>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<NotificationLog>().HasQueryFilter(n => n.StudioId == tenant.StudioId && n.DeletedAt == null);
        builder.Entity<OwnerMonthlyReport>().HasQueryFilter(r => r.StudioId == tenant.StudioId && r.DeletedAt == null);
        builder.Entity<ManualReminder>().HasQueryFilter(m => m.StudioId == tenant.StudioId && m.DeletedAt == null);
        builder.Entity<HelpSearchLog>().HasQueryFilter(h => h.StudioId == tenant.StudioId && h.DeletedAt == null);
        builder.Entity<StudioNotificationPreference>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<Conversation>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<ChatMessage>().HasQueryFilter(m => m.StudioId == tenant.StudioId && m.DeletedAt == null);
        builder.Entity<ChatMessagePhoto>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<ConversationState>().HasQueryFilter(s => s.StudioId == tenant.StudioId && s.DeletedAt == null);
        builder.Entity<SavedReply>().HasQueryFilter(r => r.StudioId == tenant.StudioId && r.DeletedAt == null);
        builder.Entity<ClientNote>().HasQueryFilter(n => n.StudioId == tenant.StudioId && n.DeletedAt == null);
        builder.Entity<Waitlist>().HasQueryFilter(w => w.StudioId == tenant.StudioId && w.DeletedAt == null);
        builder.Entity<BoothRentSchedule>().HasQueryFilter(b => b.StudioId == tenant.StudioId && b.DeletedAt == null);
        builder.Entity<BoothRentCharge>().HasQueryFilter(b => b.StudioId == tenant.StudioId && b.DeletedAt == null);
        builder.Entity<GiftCard>().HasQueryFilter(g => g.StudioId == tenant.StudioId && g.DeletedAt == null);
        builder.Entity<Package>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<PackagePurchase>().HasQueryFilter(p => p.StudioId == tenant.StudioId && p.DeletedAt == null);
        builder.Entity<ClientReferralCode>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<ClientReferralRedemption>().HasQueryFilter(r => r.StudioId == tenant.StudioId && r.DeletedAt == null);
        builder.Entity<ClientReferralReward>().HasQueryFilter(r => r.StudioId == tenant.StudioId && r.DeletedAt == null);
        builder.Entity<Campaign>().HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);
        builder.Entity<CampaignRecipient>().HasQueryFilter(r => r.StudioId == tenant.StudioId && r.DeletedAt == null);
        // StudioId is the TARGET studio being impersonated, not the platform — see
        // ImpersonationSession's doc comment. Filtered like every other TenantEntity so
        // GetMyStudioAuditLog-style owner reads work unmodified; the admin's own commands
        // (StartImpersonationCommand has no tenant_id claim, EndImpersonationSessionCommand
        // likewise) use IgnoreQueryFilters() — same approved precedent as ExtendTrialCommand,
        // see architecture.md.
        builder.Entity<ImpersonationSession>().HasQueryFilter(i => i.StudioId == tenant.StudioId && i.DeletedAt == null);
        // ClientNotificationPreference — NOT filtered, dual-keyed by (UserId, StudioId); see ClientNotificationPreferenceConfiguration.

        builder.Entity<SavedPortfolioImage>(b =>
        {
            b.ToTable("SavedPortfolioImages");
            b.HasKey(s => s.Id);
            b.Property(s => s.SavedAt).IsRequired();
            // One save per user per image — enforced by unique index
            b.HasIndex(s => new { s.UserId, s.PortfolioImageId }).IsUnique();
            b.HasOne(s => s.PortfolioImage)
             .WithMany()
             .HasForeignKey(s => s.PortfolioImageId)
             .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Review>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.Property(r => r.AuthorName).HasMaxLength(200).IsRequired();
            entity.Property(r => r.Body).HasMaxLength(2000).IsRequired();
            entity.Property(r => r.Rating).IsRequired();

            // No HasQueryFilter — reviews are public cross-tenant data.
            entity.HasIndex(r => r.StudioId);
            entity.HasIndex(r => r.ArtistId);
            entity.HasIndex(r => r.PortfolioImageId);
            entity.HasIndex(r => r.AppointmentId);
            // Eligibility is per-completed-appointment, not a lifetime cap per author:
            // one studio review and one artist review per appointment (a client can
            // leave both from the same visit — they're different rows/targets — but
            // can't double-submit either one for the same appointment). MySQL treats
            // NULL as distinct in composite unique indexes, so artist-review rows
            // (StudioId null) and portfolio-image rows (AppointmentId null) never
            // collide with these.
            entity.HasIndex(r => new { r.AppointmentId, r.StudioId }).IsUnique();
            entity.HasIndex(r => new { r.AppointmentId, r.ArtistId }).IsUnique();
            entity.HasIndex(r => new { r.AuthorUserId, r.PortfolioImageId }).IsUnique();

            entity.HasOne<PortfolioImage>()
                  .WithMany()
                  .HasForeignKey(r => r.PortfolioImageId)
                  .OnDelete(DeleteBehavior.Cascade)
                  .IsRequired(false);

            // SetNull (not Cascade) — a review is a historical record and should
            // survive even if its appointment is later removed.
            entity.HasOne<Appointment>()
                  .WithMany()
                  .HasForeignKey(r => r.AppointmentId)
                  .OnDelete(DeleteBehavior.SetNull)
                  .IsRequired(false);
        });

        builder.Entity<FeedbackReport>(entity =>
        {
            entity.HasKey(r => r.Id);

            entity.Property(r => r.SubmitterRole).HasMaxLength(20).IsRequired();
            entity.Property(r => r.StudioName).HasMaxLength(200).IsRequired();
            entity.Property(r => r.Type).HasConversion<string>().HasMaxLength(30).IsRequired();
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(r => r.Title).HasMaxLength(150).IsRequired();
            entity.Property(r => r.Body).HasMaxLength(2000).IsRequired();
            entity.Property(r => r.AdminNote).HasMaxLength(1000);

            // SUPPORT-ASSISTANT 17.1. The defaults say what every request was before: written in the form, read by the team.
            entity.Property(r => r.GuestEmail).HasMaxLength(FeedbackReport.MaxGuestEmailLength);
            entity.Property(r => r.Category).HasConversion<string>().HasMaxLength(20).IsRequired()
                  .HasDefaultValue(SupportCategory.Other).HasSentinel(SupportCategory.Other);
            entity.Property(r => r.RoutedTo).HasConversion<string>().HasMaxLength(20).IsRequired()
                  .HasDefaultValue(SupportRoute.PlatformAdmin).HasSentinel(SupportRoute.PlatformAdmin);
            entity.Property(r => r.Source).HasConversion<string>().HasMaxLength(20).IsRequired()
                  .HasDefaultValue(SupportSource.Form).HasSentinel(SupportSource.Form);
            entity.Property(r => r.AboutStudioOwner).HasDefaultValue(false);

            entity.Property(r => r.AttachmentUrls)
                  .HasConversion(
                      v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                      v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
                  .HasColumnType("json");

            // No HasQueryFilter — admin reads across all studios.
            entity.HasIndex(r => r.StudioId);
            // "Do I have a new answer?" is asked on every page of a signed-in person.
            entity.HasIndex(r => r.SubmitterUserId);
            entity.HasIndex(r => r.Status);
            entity.HasIndex(r => r.CreatedAt);

            entity.HasMany(r => r.Messages)
                  .WithOne()
                  .HasForeignKey(m => m.FeedbackReportId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<FeedbackMessage>(entity =>
        {
            entity.HasKey(m => m.Id);

            entity.Property(m => m.AuthorRole).HasMaxLength(20).IsRequired();
            entity.Property(m => m.Body).HasMaxLength(2000).IsRequired();

            // No HasQueryFilter — child of a non-tenant entity, same as FeedbackReport itself.
            entity.HasIndex(m => m.FeedbackReportId);
        });

        builder.Entity<UserOnboardingState>(entity =>
        {
            entity.HasKey(u => u.Id);

            entity.Property(u => u.Role).HasMaxLength(20).IsRequired();

            // No HasQueryFilter — state belongs to the user, not a studio.
            entity.HasIndex(u => new { u.UserId, u.Role }).IsUnique();
        });

        builder.Entity<NotificationSeenMarker>(entity =>
        {
            entity.HasKey(m => m.Id);

            // No HasQueryFilter — the marker belongs to the user (same shape as UserOnboardingState). One per
            // (user, studio); an admin's platform-wide list uses Guid.Empty as the studio.
            entity.HasIndex(m => new { m.UserId, m.StudioId }).IsUnique();
        });

        builder.Entity<PolicyNoticeReceipt>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.NoticeKey).HasMaxLength(PolicyNoticeReceipt.NoticeKeyMaxLength).IsRequired();
            entity.Property(r => r.EmailState).HasConversion<string>().HasMaxLength(20);

            // No HasQueryFilter: the receipt belongs to the user (same shape as NotificationSeenMarker).
            entity.HasIndex(r => new { r.NoticeKey, r.UserId }).IsUnique();
            entity.HasIndex(r => new { r.NoticeKey, r.EmailState });
        });

        builder.Entity<AuditLogEntry>(entity =>
        {
            entity.HasKey(a => a.Id);

            entity.Property(a => a.ActorRole).HasMaxLength(20).IsRequired();
            entity.Property(a => a.Action).HasMaxLength(100).IsRequired();
            entity.Property(a => a.TargetType).HasMaxLength(50).IsRequired();
            entity.Property(a => a.Metadata).HasColumnType("json").IsRequired();

            // No HasQueryFilter — deliberate deviation from the standard TenantEntity shape.
            // StudioId is nullable (null = platform-wide action); "who can read which rows" is
            // enforced in the query handlers (GetAuditLogHandler / GetMyStudioAuditLogHandler),
            // not here. Same non-tenant-scoped shape as FeedbackReport/UserOnboardingState above.
            entity.HasIndex(a => a.Action);
            entity.HasIndex(a => a.CreatedAt);
            entity.HasIndex(a => a.StudioId);
        });

        builder.Entity<StudioCredentialRef>(entity =>
        {
            entity.Property(c => c.Provider).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.Property(c => c.SecretPath).HasMaxLength(400).IsRequired();
            // Tenant-scoped config: one pointer per (studio, provider).
            entity.HasIndex(c => new { c.StudioId, c.Provider }).IsUnique();
        });
        builder.Entity<StudioCredentialRef>()
            .HasQueryFilter(c => c.StudioId == tenant.StudioId && c.DeletedAt == null);

        builder.Entity<ConsentTemplate>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Kind).HasConversion<string>().HasMaxLength(40).IsRequired();
            entity.Property(t => t.Version).HasMaxLength(50).IsRequired();
            entity.Property(t => t.BodyText).IsRequired();

            // No HasQueryFilter — deliberate, same rationale as AuditLogEntry above.
            // StudioId is nullable (null = platform-default template); the active template
            // for a studio is resolved explicitly in the handlers via ConsentTemplateResolver,
            // narrowing to `StudioId == tenant.StudioId || StudioId == null`, never a filter.
            entity.HasIndex(t => new { t.StudioId, t.Kind, t.IsActive });
        });

        builder.Entity<ImpersonationSession>(entity =>
        {
            entity.Property(i => i.ReasonCode).HasMaxLength(500).IsRequired();
            entity.HasIndex(i => i.ActorUserId);
            entity.HasIndex(i => i.ExpiresAt);
        });

        builder.Entity<ConductReport>(entity =>
        {
            entity.ToTable("ConductReports");
            entity.HasKey(r => r.Id);

            entity.Property(r => r.Category).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(r => r.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            entity.Property(r => r.Reason).HasMaxLength(2000).IsRequired();
            entity.Property(r => r.ReporterName).HasMaxLength(200).IsRequired();
            entity.Property(r => r.ResolutionNote).HasMaxLength(2000);

            // Same JSON column conversion as FeedbackReport.AttachmentUrls above.
            entity.Property(r => r.AttachmentUrls)
                  .HasConversion(
                      v => JsonSerializer.Serialize(v, (JsonSerializerOptions?)null),
                      v => JsonSerializer.Deserialize<List<string>>(v, (JsonSerializerOptions?)null) ?? new List<string>())
                  .HasColumnType("json");

            // No HasQueryFilter — deliberate, same rationale as AuditLogEntry above; the
            // target's studio is unrelated to the filing client's own current tenant.
            entity.HasIndex(r => r.StudioId);
            entity.HasIndex(r => r.ArtistId);
            entity.HasIndex(r => r.Status);
        });
    }
}
