using Amazon.Runtime;
using Amazon.S3;
using Hangfire;
using Hangfire.MySql;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.ExchangeRates;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.Infrastructure.Services.Marketing;
using Pena_e_Arte.Infrastructure.Services.Social;
using Pena_e_Arte.Infrastructure.Services.BookingDrafts;
using Pena_e_Arte.Infrastructure.Services.Legal;
using Pena_e_Arte.Infrastructure.Services.Waitlists;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.Infrastructure.Services.TwoStep;
using Resend;
using StackExchange.Redis;
using Twilio;

namespace Pena_e_Arte.Infrastructure.Extensions;

public static class InfrastructureServiceExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Every MySqlConnector pool gets a cap set here, in git, rather than one inherited from the secret's
        // "Maximum Pool Size". Production and staging share one DigitalOcean cluster with max_connections 151, and the
        // per-environment app cap (Database:AppMaxPoolSize, set in each overlay's ConfigMap) plus the fixed Hangfire
        // cap below are sized together so that every pod, including a deploy's surge pod, fits under it. The
        // arithmetic is in docs/claude/architecture.md ("Every connection pool has a real cap"). Unset (local runs,
        // CI), the connection string's own value applies.
        DatabasePoolCaps poolCaps = DatabasePoolCaps.From(
            configuration.GetConnectionString("Default")!,
            configuration.GetValue<int?>(DatabasePoolCaps.AppMaxPoolSizeKey));
        string connectionString = poolCaps.AppConnectionString;
        services.AddSingleton(poolCaps);

        services.AddScoped<SubscriptionCacheInvalidationInterceptor>();
        services.AddDbContext<AppDbContext>((sp, options) =>
            options.UseMySql(
                connectionString,
                DatabaseServerVersion.MySql,
                mysql => mysql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .AddInterceptors(sp.GetRequiredService<SubscriptionCacheInvalidationInterceptor>()));
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IAppDbConnectionScope, AppDbConnectionScope>();

        // IAppDbContextFactory hands out independent IAppDbContext instances for code that needs
        // to run several queries concurrently (a single DbContext can't serve overlapping
        // operations — see GetTrafficBreakdownQuery). EF Core's own IDbContextFactory<T> can't be
        // used here: it resolves against the root provider, so it can't inject AppDbContext's
        // scoped constructor dependencies (ICurrentTenant, the interceptor above) — confirmed via
        // a real startup failure, not a theoretical concern. AppDbContextRuntimeFactory instead
        // opens a genuine new DI scope per call via IServiceScopeFactory, so AppDbContext gets
        // built exactly like it is for a normal HTTP request.
        services.AddSingleton<IAppDbContextFactory, AppDbContextRuntimeFactory>();

        services.AddIdentityCore<IdentityUser>(options =>
        {
            options.Password.RequireDigit = true;
            options.Password.RequiredLength = 8;
            options.Password.RequireNonAlphanumeric = false;
            // No lockout setting: wrong passwords are counted by ISignInPace, which slows them down and never locks an
            // account. Identity's lockout is used only to close one for good (DisableLoginAsync).
        })
        .AddRoles<IdentityRole>()
        .AddEntityFrameworkStores<AppDbContext>()
        .AddDefaultTokenProviders();

        // Default token lifespan is 1 day; tighten to 1 hour for password-reset and
        // email-confirmation links (both use the "Default" provider). A user whose
        // verification link expires can request a new one via /auth/resend-verification.
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
        services.AddSharedDataProtection(configuration);

        var redisConnectionString = configuration["Redis:ConnectionString"]!;
        services.AddStackExchangeRedisCache(options =>
            options.Configuration = redisConnectionString + ",abortConnect=false");
        services.AddSingleton<IConnectionMultiplexer>(
            ConnectionMultiplexer.Connect(redisConnectionString + ",abortConnect=false"));

        string hangfireConnectionString = poolCaps.HangfireConnectionString;

        services.AddHangfire((serviceProvider, config) => config
            .SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
            .UseSimpleAssemblyNameTypeSerializer()
            .UseRecommendedSerializerSettings()
            .UseStorage(new MySqlStorage(hangfireConnectionString, new MySqlStorageOptions
            {
                TablesPrefix = "hangfire_",
                // Hangfire.MySqlStorage 2.0.3's own installer defines hangfire_DistributedLock
                // with NO primary key at all — DigitalOcean Managed MySQL enforces
                // sql_require_primary_key=ON by default (most local/CI MySQL doesn't), which
                // rejects that exact CREATE TABLE deterministically, every time, leaving the
                // schema permanently stuck 3 tables short. Invisible to any test suite whose
                // MySQL uses default settings. The corrected schema (a real migration, not this
                // library) now owns table creation — see
                // Migrations/20260904210000_AddHangfireSchema.cs. Found and fixed 2026-09-04.
                PrepareSchemaIfNecessary = false
            }))
            .UseFilter(new HangfireJobOutcomeLogFilter(
                serviceProvider.GetRequiredService<ILogger<HangfireJobOutcomeLogFilter>>())));
        // WorkerCount is pinned rather than left to Hangfire's default (min(ProcessorCount x 5, 20)): the default
        // follows the pod's CPU limit, and the Hangfire pool cap is sized for this many workers.
        services.AddHangfireServer(options => options.WorkerCount = DatabasePoolCaps.HangfireWorkersPerServer);

        // Redis backplane: production runs two API replicas, so a hub message sent from one pod
        // (a chat message, a notification, a live-traffic snapshot) must also reach the clients
        // whose connections live on the other pod. Without it those messages silently never
        // arrive. The backplane only distributes messages between servers — it does NOT make
        // negotiate + connect land on the same pod; the frontend avoids that by connecting over
        // WebSockets with skipNegotiation (see frontend/src/shared/signalr/createHubConnection.ts).
        // The prefix keeps SignalR's channels apart from any other pub/sub use of the same Redis.
        // ConnectionFactory waits (max 5 s) for the connection before the backplane subscribes — see
        // RedisConnectionWait for the pod-start race this closes ("Not connected to Redis." on every deploy).
        services.AddSignalR()
            .AddStackExchangeRedis(redisConnectionString + ",abortConnect=false", options =>
            {
                options.Configuration.ChannelPrefix = RedisChannel.Literal("pena-e-arte:signalr");
                options.ConnectionFactory = async writer =>
                {
                    IConnectionMultiplexer connection = await ConnectionMultiplexer.ConnectAsync(options.Configuration, writer);
                    await RedisConnectionWait.WaitUntilConnectedAsync(
                        connection, TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(250));
                    return connection;
                };
            });

        // W9 (9 Dec 2026): no Stripe API client is registered and no Stripe API key is read. Stripe billing (Flow B)
        // is removed; the Flow-A payment-intent and refund services went earlier with the Stripe aggregator payment
        // service. RUN11 (14 Dec 2026) removed the last user of the Stripe.net package, the old Connect webhook's
        // signature check; the package reference itself is a removal candidate.

        TwilioClient.Init(
            configuration["Twilio:AccountSid"]!,
            configuration["Twilio:AuthToken"]!);

        // Options-lambda overload, not the string overload — the latter throws eagerly on an
        // empty API key, which would crash startup in any environment where Resend isn't yet
        // configured (matches Stripe/Twilio here, which also don't validate at startup).
        services.AddResend(options => options.ApiToken = configuration["Resend:ApiKey"] ?? "");

        services.Configure<R2Options>(configuration.GetSection(R2Options.Section));
        R2Options r2Opts = configuration.GetSection(R2Options.Section).Get<R2Options>()!;
        if (!string.IsNullOrEmpty(r2Opts.AccountId))
        {
            AmazonS3Config s3Config = CreateR2S3Config(r2Opts.AccountId);
            services.AddSingleton<IAmazonS3>(
                new AmazonS3Client(new BasicAWSCredentials(r2Opts.AccessKeyId, r2Opts.SecretAccessKey), s3Config));
            services.AddSingleton<IR2Service, R2Service>();

            // Deliberately a SEPARATE credential from the primary IAmazonS3 above — see
            // R2Options.BackupAccessKeyId's comment for why (R2ExportService downloads via the
            // primary client and uploads via this one, so a misconfigured/compromised backup
            // token can never touch the app's actual production storage path).
            services.AddKeyedSingleton<IAmazonS3>("r2-backup",
                new AmazonS3Client(new BasicAWSCredentials(r2Opts.BackupAccessKeyId, r2Opts.BackupSecretAccessKey), s3Config));
            // Scoped since RUN16: the backup expiry keeps its clocks in the database (BackupObjectExpiry).
            services.AddScoped<IR2ExportService, R2ExportService>();
        }
        else
        {
            services.AddSingleton<IR2Service, NullR2Service>();
            services.AddScoped<IR2ExportService, NullR2ExportService>();
        }
        services.AddTransient<R2ExportJob>();

        services.Configure<RetentionOptions>(configuration.GetSection(RetentionOptions.Section));
        services.AddTransient<RetentionPurgeJob>();
        services.AddTransient<UserSessionCleanupJob>();
        services.AddTransient<GuestPendingUploadCleanupJob>();
        services.AddTransient<BookingDraftExpiryJob>();
        services.AddTransient<StoredObjectReferenceReader>();
        services.Configure<OrphanedObjectSweepOptions>(configuration.GetSection(OrphanedObjectSweepOptions.Section));
        services.AddTransient<OrphanedObjectSweepJob>();
        services.Configure<SubscriptionLifecycleSweepOptions>(configuration.GetSection(SubscriptionLifecycleSweepOptions.Section));
        services.AddTransient<SubscriptionLifecycleSweepJob>();
        services.AddTransient<UnpaidCashPlanSteps>();
        // The sweep sends the 48-hour trial warning through it (rule 5); Hangfire also runs it as a scheduled job.
        services.AddTransient<TrialExpiryWarningJob>();
        services.AddTransient<PokSubscriptionReconciliationJob>();
        services.AddTransient<PlatformAlertsJob>();
        services.AddTransient<PokPeriodEndChargeJob>();
        services.AddTransient<LaunchOfferStepUpJob>();
        services.AddTransient<PolicyNoticeEmailJob>();

        // Secrets backend (Vault by default — see docs/infra/ADR-0002-secrets-management.md).
        // Real VaultClient construction is deferred to first use via LazyVaultClient — its
        // constructor validates Vault:Address eagerly and throws on an empty/invalid URI, which
        // would otherwise crash DI resolution (not just "fails closed at use time") in any
        // environment where Vault isn't configured, since PokPaymentProvider resolves
        // ISecretsProvider in its own constructor. Real consumer: ConnectPokAccountCommand writes
        // here, PokPaymentProvider reads here (ADR-0001 per-tenant POK credentials).
        // IVaultClient is its own registration so VaultSecretsProvider can be unit-tested against
        // a substitute client instead of a real Vault server.
        services.Configure<VaultOptions>(configuration.GetSection(VaultOptions.Section));
        services.AddSingleton<VaultSharp.IVaultClient, LazyVaultClient>();
        services.AddSingleton<ISecretsProvider, VaultSecretsProvider>();

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentTenant, CurrentTenantService>();
        services.AddScoped<ICurrentUser, CurrentUserService>();
        services.AddScoped<IRequestSessionContext, RequestSessionContext>();
        // SESS2: ended sessions, checked on every request by the JWT bearer handler (Redis; fails open).
        services.AddSingleton<ISessionRevocationStore, RedisSessionRevocationStore>();
        // Wrong passwords slow the next try down; account emails go to one address once a minute (Redis; both fail open).
        services.AddSingleton<ISignInPace, RedisSignInPace>();
        services.AddSingleton<IAuthMailPace, RedisAuthMailPace>();
        services.AddSingleton<StandInPassword>();
        // AUTH-SECOND-STEP: the ticket between the two steps (Redis; fails closed) and the authenticator app's side of it.
        services.AddSingleton<ITwoStepTickets, RedisTwoStepTickets>();
        services.AddSingleton<IAppKeyProtector, AppKeyProtector>();
        services.Configure<SecondStepOptions>(configuration.GetSection(SecondStepOptions.Section));
        services.AddScoped<ITwoStepService, TwoStepService>();
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<IRealtimeNotifier, RealtimeNotifier>();
        services.AddScoped<IJobScheduler, JobScheduler>();
        services.AddScoped<ISlotLocker, SlotLocker>();
        // Flow A card provider: POK (ADR-0001). Per-studio credentials, resolved inside the
        // provider — a studio with none connected gets PaymentProviderNotConnectedException, not
        // NullPaymentProvider (kept only as a standalone class for tests/seeder compilation).
        services.Configure<PokOptions>(configuration.GetSection(PokOptions.Section));
        services.Configure<CardDepositOptions>(configuration.GetSection(CardDepositOptions.Section));
        services.AddPokHttpClient();
        services.AddScoped<PokAuthClient>();
        services.AddScoped<IPokTokenCache>(sp => sp.GetRequiredService<PokAuthClient>());
        services.AddScoped<IPokCredentialVerifier, PokCredentialVerifier>();
        services.AddScoped<IPaymentProvider, PokPaymentProvider>();
        services.AddScoped<IPokCardTokenService, PokCardTokenService>();
        // Flow B (W1): TattooOS's own billing through POK Subscriptions, as a platform merchant.
        services.Configure<PokSubscriptionOptions>(configuration.GetSection(PokSubscriptionOptions.Section));
        services.AddScoped<IPokSubscriptionClient, PokSubscriptionClient>();
        // W1 S3: the one apply method (POK state -> Subscription row), used by the event job, reconciliation, retry, re-sync.
        services.AddScoped<Application.Billing.PokSubscriptions.PokSubscriptionSync>();
        // W1 S4a: POK-first cancel (owner, admin, suspension), applied through the sync above.
        services.AddScoped<Application.Billing.PokSubscriptions.PokCancellation>();
        services.AddScoped<Application.Billing.PokSubscriptions.PokUpgradeCompletion>();
        // W6: the owner monthly summary (job on the 1st, admin re-run).
        services.AddScoped<Application.Reports.OwnerMonthly.OwnerMonthlyReportGenerator>();
        services.AddScoped<Application.Appointments.Readiness.ReadinessReminderSender>();
        services.Configure<BillingOptions>(configuration.GetSection(BillingOptions.Section));
        services.AddSingleton<IBillingProviderSettings, BillingProviderSettings>();
        // W1 S5a: the launch offer, off unless LaunchOffer:EndsAtUtc is set (runbook step 7.4, Phi's go).
        services.AddLaunchOffer(configuration);
        // PRIVACY-NOTICE: telling every account holder before the Privacy Policy changes, off unless
        // PolicyNotice:EffectiveDate is set (step B, Phi's go).
        services.AddPolicyNotice(configuration);
        // W1 S4d: the first-month refund, off unless Billing:FirstMonthRefund:Enabled (after Terms L12, Phi's go).
        services.AddFirstMonthRefund(configuration);
        // S4-auto: an upgrade on the saved card, off unless PokSubscriptions:SavedCardPlanChangeEnabled (Phi's go).
        services.AddSingleton<Application.Billing.PokSubscriptions.ISavedCardPlanChange, SavedCardPlanChange>();
        services.AddScoped<Application.Billing.PokSubscriptions.PokSavedCardUpgrade>();
        // S4-auto: the saved-card charge at the period end (same switch). S5b: the step-up after the launch offer, off
        // unless LaunchOffer:StepUpEnabled.
        services.AddScoped<Application.Billing.PokSubscriptions.PokPeriodEndCharger>();
        services.AddSingleton<Application.Billing.PokSubscriptions.ILaunchOfferStepUpSwitch, LaunchOfferStepUpSwitch>();
        // D29 step 1: switches for the public pricing page, all off unless the Pricing section sets them.
        services.AddPricingPage(configuration);
        services.AddMessagingSettings(configuration);
        services.AddSupportAssistant(configuration);

        services.AddScoped<IPortableProfileService, PortableProfileService>();
        services.AddScoped<IQrCodeService, QrCodeService>();
        services.AddSingleton<IConsentFormPdfService, ConsentFormPdfService>();
        services.AddSingleton<IPaymentInvoiceService, PaymentInvoiceService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationPreferenceService, NotificationPreferenceService>();
        services.AddScoped<ISubscriptionAccessService, SubscriptionAccessService>();
        services.AddScoped<IPlanLimitService, PlanLimitService>();
        services.AddScoped<Pena_e_Arte.Application.Notifications.ISmsAllowance, SmsAllowance>();
        services.AddScoped<Pena_e_Arte.Application.Campaigns.ICampaignEmailAllowance, CampaignEmailAllowance>();
        services.AddScoped<Pena_e_Arte.Application.Appointments.IBookingCapNotifier, BookingCapNotifier>();
        services.AddScoped<IManualReminderQuotaService, ManualReminderQuotaService>();
        services.AddSingleton<IEmailRenderer, EmailRenderer>();
        services.AddSingleton<IAppSettings, AppSettings>();

        services.Configure<InstagramOptions>(configuration.GetSection(InstagramOptions.Section));
        services.AddHttpClient("Instagram");
        services.AddSingleton<ITokenEncryptor, AesTokenEncryptor>();
        services.AddSingleton<IInstagramStateSigner, InstagramStateSigner>();
        services.AddSingleton<IMetaSignedRequestParser, MetaSignedRequestParser>();
        services.AddScoped<IInstagramService, InstagramService>();
        services.AddTransient<InstagramSyncJob>();

        // Social verification (Instagram/TikTok/Facebook/X/YouTube) — config-gated, see
        // ISocialOAuthProvider.IsConfigured. Instagram's provider/checker wrap the
        // InstagramOptions/IInstagramService already registered above rather than
        // duplicating them.
        services.Configure<SocialSigningOptions>(configuration.GetSection(SocialSigningOptions.Section));
        services.Configure<TikTokOptions>(configuration.GetSection(TikTokOptions.Section));
        services.Configure<FacebookOptions>(configuration.GetSection(FacebookOptions.Section));
        services.Configure<XOptions>(configuration.GetSection(XOptions.Section));
        services.Configure<YouTubeOptions>(configuration.GetSection(YouTubeOptions.Section));
        services.AddHttpClient("TikTok");
        services.AddHttpClient("Facebook");
        services.AddHttpClient("X");
        services.AddHttpClient("YouTube");
        services.AddSingleton<ISocialOAuthStateSigner, SocialOAuthStateSigner>();

        services.Configure<MarketingOptOutOptions>(configuration.GetSection(MarketingOptOutOptions.Section));
        services.AddSingleton<IMarketingOptOutSigner, MarketingOptOutSigner>();
        // OPT2: the signed preference link and the one-click unsubscribe URL. Key derived from Jwt:SecretKey (HKDF).
        services.AddSingleton<IClientPreferenceLinkTokens, ClientPreferenceLinkTokens>();
        // Over the shared Data Protection key ring (AddSharedDataProtection); no key of its own.
        services.AddSingleton<IWaitlistClaimTokens, WaitlistClaimTokens>();
        // C05: the same pattern and the same shared ring, under its own purpose.
        services.AddSingleton<IBookingDraftResumeTokens, BookingDraftResumeTokens>();
        // RUN17 (D2): the owner's personal number for the tax invoice, same shared ring, its own purpose.
        services.AddSingleton<IPersonalNumberProtector, Services.BillingDetails.PersonalNumberProtector>();
        services.AddTransient<StorageReconciliationJob>();
        services.AddTransient<StorageCapNoticeJob>();
        services.AddTransient<VaultHealthCheckJob>();
        // Polled every 5 minutes — no framework request logging, or it would log a line each run.
        services.AddHttpClient(VaultHealthCheckJob.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(5))
            .RemoveAllLoggers();
        // TD11: Vault's seal state for /health and the admin Health page (sys/health only, 2 s, cached 30 s in Redis).
        // Asked by every /health request whose cache entry has expired: no request logging either.
        services.AddScoped<IVaultHealthProbe, VaultHealthProbe>();
        services.AddHttpClient(VaultHealthProbe.HttpClientName, client => client.Timeout = VaultHealthProbe.Timeout)
            .RemoveAllLoggers();
        services.AddTransient<SendCampaignJob>();

        // Bank of Albania EUR/ALL rate for the lek shown next to euro amounts (Albanian EUR studios).
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(BankOfAlbaniaRateFetcher.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddTransient<BankOfAlbaniaRateFetcher>();
        // PB5: the admin Health page reads Hangfire's monitoring API (counts, failure types, recurring jobs). Read-only.
        services.AddScoped<IBackgroundJobMonitor, HangfireJobMonitor>();
        services.AddScoped<IExchangeRateProvider, ExchangeRateProvider>();
        services.AddScoped<IReferenceAmountSnapshotter, ReferenceAmountSnapshotter>();
        services.AddTransient<ExchangeRateFetchJob>();

        // Webhooks — reuses the Instagram token encryptor above (see ITokenEncryptor's own
        // "generalise this" note) rather than a second encryption key just for this.
        services.AddHttpClient("Webhooks", client => client.Timeout = TimeSpan.FromSeconds(10));
        services.AddTransient<WebhookDeliveryJob>();

        services.AddScoped<ISocialOAuthProvider, InstagramSocialOAuthProvider>();
        services.AddScoped<ISocialOAuthProvider, TikTokSocialOAuthProvider>();
        services.AddScoped<ISocialOAuthProvider, FacebookSocialOAuthProvider>();
        services.AddScoped<ISocialOAuthProvider, XSocialOAuthProvider>();
        services.AddScoped<ISocialOAuthProvider, YouTubeSocialOAuthProvider>();
        services.AddScoped<ISocialOAuthProviderFactory, SocialOAuthProviderFactory>();

        services.AddScoped<ISocialBioChecker, InstagramBioChecker>();
        services.AddScoped<ISocialBioChecker, TikTokBioChecker>();
        services.AddScoped<ISocialBioChecker, FacebookBioChecker>();
        services.AddScoped<ISocialBioChecker, XBioChecker>();
        services.AddScoped<ISocialBioChecker, YouTubeBioChecker>();
        services.AddScoped<ISocialBioCheckerFactory, SocialBioCheckerFactory>();

        services.Configure<GoogleOptions>(configuration.GetSection(GoogleOptions.Section));
        services.Configure<AppleOptions>(configuration.GetSection(AppleOptions.Section));
        services.AddHttpClient("OAuthJwks");
        services.AddScoped<IOAuthTokenValidator, OAuthTokenValidator>();

        // GeoIpService/UserAgentParserService are stateless wrappers over thread-safe underlying
        // readers/parsers (DatabaseReader, UAParser.Parser) — safe as singletons.
        services.AddSingleton<IGeoIpService, GeoIpService>();
        services.AddSingleton<IUserAgentParser, UserAgentParserService>();
        services.AddSingleton<ITrafficConnectionCounter, TrafficConnectionCounter>();
        services.AddScoped<ITrafficPresenceReader, TrafficPresenceService>();
        services.AddHostedService<TrafficBroadcastService>();

        return services;
    }

    // Hangfire's own connection only, never EF Core's:
    // - AllowUserVariables: Hangfire.MySqlStorage's dashboard (the Recurring Jobs page) uses a MySQL
    //   user variable (@rownum); MySqlConnector rejects that unless allowed, so the page returned 500.
    // - UseXaTransactions = false: Hangfire.MySqlStorage writes inside a TransactionScope, which
    //   MySqlConnector runs as an XA transaction by default. An XA transaction whose client goes away
    //   at the wrong moment stays on the server with its locks until an admin rolls it back by XID —
    //   which DigitalOcean's doadmin can't even list (no XA_RECOVER_ADMIN). Found 2026-10-28: one left
    //   by the 15 Oct migration Job held staging's hangfire_Set for 13 days, so every new recurring
    //   job and scheduled job insert there timed out. A plain transaction is rolled back by the server
    //   when its connection drops; Hangfire uses one connection per scope, so it needs nothing more.
    // - MaximumPoolSize: the options above make this a different connection string from the app's, so MySqlConnector
    //   gives Hangfire a pool of its own. Until 1 Dec 2026 that pool inherited the app's cap (50 per pod in
    //   production), which nobody had counted against max_connections. It now has its own, sized for
    //   DatabasePoolCaps.HangfireWorkersPerServer workers plus the server's background processes (HangfirePoolCapIntegrationTests).
    internal static string BuildHangfireConnectionString(string connectionString)
    {
        MySqlConnectionStringBuilder builder = new(connectionString)
        {
            AllowUserVariables = true,
            UseXaTransactions = false,
            MaximumPoolSize = DatabasePoolCaps.HangfireMaxPoolSizePerPod,
        };
        builder.MinimumPoolSize = Math.Min(builder.MinimumPoolSize, builder.MaximumPoolSize);
        return builder.ConnectionString;
    }

    // AWSSDK.S3 4.x defaults both checksum settings to WHEN_SUPPORTED, which sends uploads as
    // STREAMING-AWS4-HMAC-SHA256-PAYLOAD-TRAILER. Cloudflare R2 does not implement that and
    // answers "not implemented" (found 2026-10-02: the monthly industry-report upload failed).
    // WHEN_REQUIRED restores the pre-4.x behaviour R2 supports.
    internal static AmazonS3Config CreateR2S3Config(string accountId) => new()
    {
        ServiceURL = $"https://{accountId}.r2.cloudflarestorage.com",
        ForcePathStyle = true,
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
    };

    // POK puts the merchant id and full order ids in the request path
    // (/merchants/{merchantId}/sdk-orders/{orderId}/...), and IHttpClientFactory's default logging
    // handlers write every request URI at Information ("Sending HTTP request {HttpMethod} {Uri}") —
    // .NET only redacts the query string. Seen in the 2026-10-14 staging gate (C-17), so this client
    // gets no framework loggers; PokPaymentProvider logs its own order references (8-char prefixes).
    internal static IHttpClientBuilder AddPokHttpClient(this IServiceCollection services) =>
        services.AddHttpClient("Pok", client => client.Timeout = TimeSpan.FromSeconds(20))
            .RemoveAllLoggers();
}
