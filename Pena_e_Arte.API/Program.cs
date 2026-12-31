using System.Reflection;
using FluentValidation;
using Hangfire;
using MediatR;
using Pena_e_Arte.Infrastructure.Jobs;
using Microsoft.AspNetCore.Identity;
using Pena_e_Arte.API.Endpoints;
using Pena_e_Arte.API.Extensions;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Infrastructure.Extensions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Infrastructure.Persistence.Seed;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.DataProtection;
using Pena_e_Arte.Infrastructure.Services.Legal;
using Pena_e_Arte.Infrastructure.Services.Pok;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Serilog;

Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

    builder.Host.UseSerilog((context, services, logConfig) =>
        logConfig
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext());

    builder.Services.AddInfrastructure(builder.Configuration);

    Assembly applicationAssembly = typeof(ValidationBehavior<,>).Assembly;
    builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(applicationAssembly));
    builder.Services.AddValidatorsFromAssembly(applicationAssembly);
    builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(ValidationBehavior<,>));
    builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(PlanLimitBehavior<,>));
    builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(AuditLogBehavior<,>));
    // Last, so it wraps only the handler: one open connection for requests marked IHoldsOneConnection.
    builder.Services.AddTransient(typeof(IPipelineBehavior<,>), typeof(OneConnectionBehavior<,>));
    builder.Services.AddScoped<ClientRecordLinker>();
    builder.Services.AddScoped<TwoStepGuard>();
    builder.Services.AddScoped<TwoStepNews>();
    // PB5: the admin Health page's Core tile runs the registered health checks (database, Redis, Vault) in process.
    builder.Services.AddScoped<ICoreHealthChecks, CoreHealthChecks>();

    builder.Services.AddApiAuthentication(builder.Configuration);
    builder.Services.AddApiAuthorization();
    builder.Services.AddApiOpenTelemetry(builder.Configuration);
    builder.Services.AddApiCors(builder.Configuration, builder.Environment);
    builder.Services.AddApiRateLimiting();

    // database + Redis (tagged "ready") and, on /health only, Vault (TD11). See HealthCheckExtensions.
    builder.Services.AddApiHealthChecks();

    WebApplication app = builder.Build();

    // The effective pool caps, so a deploy can be checked against the max_connections arithmetic in
    // docs/claude/architecture.md. Numbers only: the connection strings themselves carry the password.
    DatabasePoolCaps poolCaps = app.Services.GetRequiredService<DatabasePoolCaps>();
    Log.Information(
        "Database pool caps: app {AppMaxPoolSize}, Hangfire {HangfireMaxPoolSize}, Hangfire workers {HangfireWorkerCount}",
        poolCaps.AppMaxPoolSize, poolCaps.HangfireMaxPoolSize, poolCaps.HangfireWorkerCount);

    // Refuses to start with per-pod Data Protection keys (see DataProtectionExtensions).
    DataProtectionExtensions.EnsureSharedKeyRepository(app.Services);
    // RUN18 (PN-KEYRING): Production and Staging refuse to start without the key ring's encryption key (fail closed).
    KeyRingEncryptionMode keyRingMode = KeyRingRotation.EnsureMode(app.Services);
    if (keyRingMode == KeyRingEncryptionMode.AllowedUnencrypted)
        Log.Warning("Data Protection key ring: not encrypted (DataProtection:AllowUnencryptedKeyRing, staged rollout)");
    else
        Log.Information("Data Protection key ring: {KeyRingMode}", keyRingMode);

    // Refuses to start a misconfigured billing switch (W1 S2): Pok mode needs the merchant and https POK URLs.
    BillingProviderStartupCheck.Ensure(app.Services);
    // Refuses to start with a malformed LaunchOffer:EndsAtUtc (W1 S5a); absent = no offer.
    LaunchOfferStartupCheck.Ensure(app.Services);
    // Refuses to start with a PolicyNotice date or number that can't be meant (PRIVACY-NOTICE); no date = no notice.
    PolicyNoticeStartupCheck.Ensure(app.Services);
    // Refuses to start with a period that would break a promise about an erased client's support requests.
    RetentionStartupCheck.Ensure(app.Services);

    // RUN10: a one-off Job that moves files to private storage and exits. Before migrations and seeding on purpose.
    if (args.Length > 0 && args[0] == MoveStorageCommandLine.Verb)
    {
        Environment.ExitCode = await MoveStorageCommandLine.RunAsync(app.Services, args);
        return;
    }

    // AUTH-SECOND-STEP: a one-off run for an admin who lost the phone. It changes one account and exits, like the one above.
    if (args.Length > 0 && args[0] == TurnOffTwoStepCommandLine.Verb)
    {
        Environment.ExitCode = await TurnOffTwoStepCommandLine.RunAsync(app.Services, args);
        return;
    }

    // Gated behind Migrations:ApplyOnStartup (default true, so local dotnet run / docker
    // compose behavior is unchanged) — with 2+ K8s replicas rolling out simultaneously,
    // every pod running MigrateAsync() unguarded races on the same migration history table.
    // Production sets this to false and runs exactly one migration via a dedicated K8s Job
    // (k8s/base/migration-job.yaml) before the API Deployment rolls out.
    //
    // Reused below for Hangfire's recurring-job registration too: runs once, via the
    // migration Job only, never in an API replica — kept even though the schema itself no
    // longer races (see Migrations/20260904203339_AddHangfireSchema.cs and
    // MySqlStorageOptions.PrepareSchemaIfNecessary = false: Hangfire.MySqlStorage's own
    // lazy table-creation, with no cross-process locking, is disabled entirely now).
    // Original diagnosis from this cluster's first production deploy was incomplete — it
    // looked like a pure multi-replica race (two API replicas calling
    // IRecurringJobManager.AddOrUpdate concurrently, one process's "tables already exist"
    // check short-circuiting before another finished), but a single replica, zero
    // concurrency, hit the exact same missing-hangfire_DistributedLock failure on every
    // retry — the real cause was the library's own Install.sql defining that table with no
    // primary key at all, which DigitalOcean Managed MySQL's default
    // sql_require_primary_key=ON rejects deterministically. Found 2026-09-04; see that
    // migration's doc comment for the full story.
    bool isOneTimeSetupRun = builder.Configuration.GetValue("Migrations:ApplyOnStartup", defaultValue: true);

    if (isOneTimeSetupRun)
    {
        using IServiceScope migrationScope = app.Services.CreateScope();
        AppDbContext migDb = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>();
        await migDb.Database.MigrateAsync();
    }

    // RUN18 (D4): an encrypted key is the default before anything is protected; personal numbers leave plain keys.
    // Counts only, never key ids or material.
    KeyRingStatus? keyRing = await KeyRingRotation.EnsureEncryptedDefaultAsync(app.Services);
    if (keyRing is not null)
        Log.Information(
            "Data Protection key ring: {Keys} keys, {EncryptedKeys} encrypted, {UnencryptedKeys} unencrypted; new encrypted default {CreatedEncryptedDefaultKey}; personal numbers re-protected {PersonalNumbersReprotected}, unreadable {PersonalNumbersUnreadable}; authenticator keys re-protected {AppKeysReprotected}, unreadable {AppKeysUnreadable}; unencrypted keys deleted {UnencryptedKeysDeleted}",
            keyRing.Keys, keyRing.EncryptedKeys, keyRing.UnencryptedKeys, keyRing.CreatedEncryptedDefaultKey,
            keyRing.PersonalNumbersReprotected, keyRing.PersonalNumbersUnreadable,
            keyRing.AppKeysReprotected, keyRing.AppKeysUnreadable, keyRing.UnencryptedKeysDeleted);

    await SeedRolesAsync(app);

    // Unconditional in every environment, including production — creates the platform's
    // first admin account exactly once, self-guarded on Bootstrap:AdminEmail/AdminPassword
    // being configured AND no admin already existing. See AdminBootstrapper's own doc comment.
    await AdminBootstrapper.RunAsync(app.Services, app.Configuration);

    // STAGING-TEST-ADMIN (18 Dec 2026): staging only, after the bootstrapper on purpose (it skips once any admin
    // exists, so on a fresh database the real first admin comes first). Throws when switched on outside staging;
    // off everywhere else (no StagingTestAdmin settings). See the seeder's doc comment.
    await StagingTestAdminSeeder.RunAsync(
        app.Services, app.Configuration,
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("StagingTestAdminSeeder"));

    // Unconditional, unlike the rest of DataSeeder below — Free/Starter/Growth/Premium/Pro
    // are baseline product data every environment needs, not demo data.
    // RegisterSoloArtistCommand hard-depends on a Plan named "Free" existing; bundling this
    // reconciler behind Seeding:Enabled (never true in production) left every real database
    // with zero Plan rows and solo-artist registration permanently 500ing — found 2026-09-04.
    using (IServiceScope planScope = app.Services.CreateScope())
    {
        IAppDbContext planDb = planScope.ServiceProvider.GetRequiredService<IAppDbContext>();
        Microsoft.Extensions.Logging.ILogger planLogger =
            planScope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DataSeeder");
        await DataSeeder.ReconcileCoreTiersAsync(planDb, planLogger);
    }

    // SUPPORT-ASSISTANT: the Help articles of this build, in every environment too. Whether the assistant answers is a
    // setting; a failure here is logged and never stops the API.
    await app.Services.StartSupportAssistantAsync();

    // DataSeeder upserts demo accounts with known passwords (Password123) and, on a
    // fresh database, whole fake studios/subscriptions/appointments — must never run
    // against a real production database. Opt-in via config, not IsDevelopment(), so
    // a staging environment can still enable it without matching "Development".
    if (builder.Configuration.GetValue<bool>("Seeding:Enabled"))
        await DataSeeder.SeedAsync(app.Services);

    if (isOneTimeSetupRun)
    {
        using IServiceScope jobScope = app.Services.CreateScope();
        IRecurringJobManager recurringJobs = jobScope.ServiceProvider.GetRequiredService<IRecurringJobManager>();
        recurringJobs.AddOrUpdate<IndustryReportJob>(
            "industry-report",
            j => j.RunAsync(CancellationToken.None),
            Cron.Monthly());

        recurringJobs.AddOrUpdate<PaymentReconciliationJob>(
            "payment-reconciliation",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(2));

        recurringJobs.AddOrUpdate<InstagramSyncJob>(
            "instagram-nightly-sync",
            j => j.ExecuteAsync(CancellationToken.None),
            Cron.Daily(hour: 3));

        recurringJobs.AddOrUpdate<TrafficRollupJob>(
            "traffic-rollup",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 2, minute: 30));

        recurringJobs.AddOrUpdate<RetentionPurgeJob>(
            "retention-purge",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 4)); // staggered away from reconciliation (2am) and instagram-sync (3am)

        recurringJobs.AddOrUpdate<GuestPendingUploadCleanupJob>(
            "guest-pending-upload-cleanup",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 5)); // staggered after retention-purge (4am)

        // PB3: signed-in devices that ended more than 30 days ago.
        recurringJobs.AddOrUpdate<UserSessionCleanupJob>(
            "user-session-cleanup",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 5, minute: 30));

        // Chats with the assistant live seven days (Phi, 24 Dec 2026).
        recurringJobs.AddOrUpdate<SupportChatCleanupJob>(
            "support-chat-cleanup",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 3, minute: 30)); // between instagram-sync (3am) and retention-purge (4am)

        // Saved booking drafts live seven days from their last save (S04, Phi's decision).
        recurringJobs.AddOrUpdate<BookingDraftExpiryJob>(
            "booking-draft-expiry",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 4, minute: 30)); // before the orphan sweep, so an expired draft's photos free up a day sooner

        // Report-only by default; OrphanedObjectSweep:Mode=Quarantine moves unreferenced objects to _quarantine/
        // and never hard-deletes (Phase 3, docs/infra/orphan-quarantine-runbook.md). Set it only after the lock rule.
        // After guest-pending-upload-cleanup (5am), which acts first on its own prefix.
        recurringJobs.AddOrUpdate<OrphanedObjectSweepJob>(
            "orphaned-object-sweep",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 5, minute: 30));

        // Moves Trialing/GracePeriod rows whose stored date has passed (the one-shot trial jobs skip a date that moved,
        // and ExtendTrial schedules none). Report-only by default; SubscriptionLifecycleSweep:Mode=Apply makes the moves.
        // Hourly, so Status trails the dates access already reads by at most an hour once Apply is on.
        recurringJobs.AddOrUpdate<SubscriptionLifecycleSweepJob>(
            "subscription-lifecycle-sweep",
            j => j.RunAsync(CancellationToken.None),
            Cron.Hourly(minute: 17)); // off :00 and :30, where every daily job above starts

        // W1 S3: POK subscription catch-up (missed webhooks, from POK's event list) and the stale-period check. Does
        // nothing while no POK merchant is configured or used. W9: registered in both modes, and with
        // Billing:Provider = None each run does nothing and logs one Information line (PokJobSwitch).
        recurringJobs.AddOrUpdate<PokSubscriptionReconciliationJob>(
            "pok-subscription-reconciliation",
            j => j.RunAsync(CancellationToken.None),
            Cron.Hourly(minute: 41)); // off the sweep's :17 and the :00/:30 starts

        // RUN8 Phase 11: the platform-admin reminders (first paying studio, 10 paying studios, 70 emails in a day).
        // Every 5 minutes from :03, off the :00/:30 starts, so the email-volume one goes out while there's quota left.
        recurringJobs.AddOrUpdate<PlatformAlertsJob>(
            "platform-alerts",
            j => j.RunAsync(CancellationToken.None),
            "3-59/5 * * * *");

        // S4-auto: saved-card charges due at a POK period end. Does nothing (one log line) while
        // PokSubscriptions:SavedCardPlanChangeEnabled is off.
        recurringJobs.AddOrUpdate<PokPeriodEndChargeJob>(
            "pok-period-end-charges",
            j => j.RunAsync(CancellationToken.None),
            "4,19,34,49 * * * *"); // every 15 minutes, off the :00/:30 starts

        // S5b: the step-up after the launch offer. Does nothing (one log line) while LaunchOffer:StepUpEnabled is off.
        recurringJobs.AddOrUpdate<LaunchOfferStepUpJob>(
            "launch-offer-step-up",
            j => j.RunAsync(CancellationToken.None),
            Cron.Hourly(minute: 53));

        // PRIVACY-NOTICE: the email to every account holder before the Privacy Policy changes, a few at a time. Does
        // nothing (one log line) while PolicyNotice:EffectiveDate is empty or PolicyNotice:EmailsEnabled is off.
        recurringJobs.AddOrUpdate<PolicyNoticeEmailJob>(
            "policy-notice-emails",
            j => j.RunAsync(CancellationToken.None),
            "8-59/10 * * * *"); // every 10 minutes, off the :00/:30 starts

        recurringJobs.AddOrUpdate<R2ExportJob>(
            "r2-export",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 6)); // staggered after guest-pending-upload-cleanup (5am)

        recurringJobs.AddOrUpdate<PastDueReminderJob>(
            "past-due-reminder",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 7)); // staggered after r2-export (6am)

        recurringJobs.AddOrUpdate<StorageReconciliationJob>(
            "storage-reconciliation",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 8)); // staggered after past-due-reminder (7am)

        // C-8: a sealed Vault (single-node, manually unsealed — ADR-0002) alerts within minutes
        // instead of surfacing only when a client tries to pay.
        recurringJobs.AddOrUpdate<VaultHealthCheckJob>(
            "vault-health-check",
            j => j.RunAsync(CancellationToken.None),
            "*/5 * * * *");

        recurringJobs.AddOrUpdate<WaitlistNotificationExpiryJob>(
            "waitlist-notification-expiry",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 9)); // staggered after storage-reconciliation (8am)

        recurringJobs.AddOrUpdate<BoothRentChargeJob>(
            "booth-rent-charge",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 10)); // staggered after waitlist-notification-expiry (9am)

        recurringJobs.AddOrUpdate<GiftCardReconciliationJob>(
            "gift-card-reconciliation",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 11)); // staggered after booth-rent-charge (10am)

        recurringJobs.AddOrUpdate<PackagePurchaseReconciliationJob>(
            "package-purchase-reconciliation",
            j => j.RunAsync(CancellationToken.None),
            Cron.Daily(hour: 11, minute: 30)); // staggered after gift-card-reconciliation (11am)

        // Bank of Albania EUR/ALL official rate: set from the 11:30-12:00 interbank window, published on
        // business days only. Three weekday runs in Tirane time catch a late publication; a repeat run
        // for a rate date already stored is a no-op.
        RecurringJobOptions tiraneTime = new() { TimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Tirane") };
        recurringJobs.AddOrUpdate<ExchangeRateFetchJob>(
            "exchange-rate-fetch-1240", j => j.RunAsync(CancellationToken.None), "40 12 * * 1-5", tiraneTime);
        recurringJobs.AddOrUpdate<ExchangeRateFetchJob>(
            "exchange-rate-fetch-1400", j => j.RunAsync(CancellationToken.None), "0 14 * * 1-5", tiraneTime);
        recurringJobs.AddOrUpdate<ExchangeRateFetchJob>(
            "exchange-rate-fetch-1700", j => j.RunAsync(CancellationToken.None), "0 17 * * 1-5", tiraneTime);
        recurringJobs.AddOrUpdate<ExchangeRateFetchJob>(
            "exchange-rate-stale-check", j => j.CheckStaleAsync(CancellationToken.None), "0 9 * * *", tiraneTime);

        // W6 (D27): last month's owner summaries, the 1st at 08:00 Tirane time.
        recurringJobs.AddOrUpdate<OwnerMonthlyReportJob>(
            "owner-monthly-report", j => j.RunAsync(CancellationToken.None), "0 8 1 * *", tiraneTime);

        // PB2: the "get ready" email for confirmed appointments about two days ahead, daily at 09:00 Tirane time.
        recurringJobs.AddOrUpdate<ReadinessReminderJob>(
            "readiness-reminder", j => j.RunAsync(CancellationToken.None), "0 9 * * *", tiraneTime);
    }

    // k8s/base/migration-job.yaml runs this exact image as a one-off Job (restartPolicy:
    // Never) expecting the container to exit 0 once the block above finishes — but nothing
    // above this point ever did that. Every code path below runs app.Run(), which blocks
    // forever, so a migration Job that boots cleanly never completes; `kubectl wait
    // --for=condition=complete` just times out. The only reason this looked like it worked in
    // the past was almost certainly a startup exception being caught by this file's own
    // top-level try/catch (below), logged as Fatal, and then falling off the end of Program.cs
    // with a real exit code of 0 anyway — an accidental "success" that never actually proved
    // migrations/seeding ran, is indistinguishable from a genuinely completed Job, and stops
    // looking accidental the moment startup succeeds cleanly, as it does now. Found 2026-09-04
    // when a real migration hung a live production deploy. Migrations__ExitAfterMigrate is set
    // only by migration-job.yaml, never by the API Deployment's own ConfigMap.
    if (builder.Configuration.GetValue<bool>("Migrations:ExitAfterMigrate"))
    {
        Log.Information("Migration Job: setup complete, exiting.");
        return;
    }

    // Without a configured TrustedProxyCidr, the .NET runtime's own forwarded-headers hardening
    // (see ForwardedHeadersOptionsBuilder) ignores X-Forwarded-For entirely, so the API sees only
    // the K3s/Nginx ingress IP and every client shares one rate-limit bucket. Setting
    // ForwardedHeaders:TrustedProxyCidr to the ingress CIDR in production fixes that while still
    // rejecting a spoofed header from any untrusted direct client.
    app.UseForwardedHeaders(ForwardedHeadersOptionsBuilder.BuildForwardedHeadersOptions(
        app.Configuration, app.Logger));

    app.UseMiddleware<RequestIdMiddleware>();
    app.UseSerilogRequestLogging(options =>
        options.EnrichDiagnosticContext = RequestLoggingEnrichment.Enrich);
    app.UseMiddleware<ExceptionMiddleware>();
    app.UseCors();
    // UseRateLimiter must come after UseAuthentication: the "billing" policy (Phase 7 of the
    // 2026-07-26 security remediation) partitions by the caller's user-id claim, which isn't
    // populated on HttpContext.User until authentication middleware runs — verified empirically,
    // since the "auth"/"public-write"/"public-read" policies (IP-keyed, unaffected by this order)
    // predate that requirement. Moving it does not change those three policies' behavior.
    // UseApiAuthentication = UseAuthentication (JWT, unchanged) + the API key as the identity on the external API's
    // endpoints, so the rate limiter and TenantMiddleware below see the key's studio (EXT1, 9 Dec 2026).
    app.UseApiAuthentication();
    app.UseRateLimiter();
    app.UseMiddleware<TenantMiddleware>();
    app.UseAuthorization();

    app.UseHangfireDashboard(
        builder.Configuration["Hangfire:DashboardPath"] ?? "/hangfire",
        new DashboardOptions { Authorization = [new HangfireDashboardAuthFilter(builder.Configuration)] });

    // Every hub, closed when its access token expires (RT4; see HubEndpointExtensions).
    app.MapAppHubs();
    // /health/live, /health/ready (the pod probes) and /health. /health is reached from outside through the frontend
    // nginx (`location = /health`) by .github/workflows/uptime.yml (TD11), hence the per-IP public-read limit.
    app.MapApiHealthChecks().RequireRateLimiting("public-read");
    app.MapPrometheusScrapingEndpoint();

    app.MapPublicEndpoints();
    app.MapContactEndpoints();
    app.MapSavedImagesEndpoints();
    app.MapPublicDesignEndpoints();
    app.MapAuthEndpoints();
    app.MapAppointmentEndpoints();
    app.MapDashboardEndpoints();
    app.MapDepositRuleEndpoints();
    app.MapServiceEndpoints();
    app.MapPromoCodeEndpoints();
    app.MapArtistEndpoints();
    app.MapInstagramEndpoints();
    app.MapInstagramCallbackEndpoint();
    app.MapSocialEndpoints();
    app.MapSocialCallbackEndpoint();
    app.MapClientEndpoints();
    app.MapDesignEndpoints();
    app.MapStudioEndpoints();
    app.MapBillingEndpoints();
    app.MapFormEndpoints();
    app.MapPaymentEndpoints();
    app.MapSavedPaymentMethodEndpoints();
    app.MapNotificationEndpoints();
    app.MapManualReminderEndpoints();
    app.MapFileEndpoints();
    app.MapReferralEndpoints();
    app.MapClientReferralEndpoints();
    app.MapCampaignEndpoints();
    app.MapMarketingEndpoints();
    app.MapEmailPreferenceLinkEndpoints();
    app.MapPlatformEndpoints();
    app.MapFeedbackEndpoints();
    app.MapReviewEndpoints();
    app.MapHelpEndpoints();
    app.MapSupportAssistantEndpoints();
    app.MapPolicyNoticeEndpoints();
    app.MapSearchEndpoints();
    app.MapReportEndpoints();
    app.MapConductReportEndpoints();
    app.MapMessagingEndpoints();
    app.MapSavedReplyEndpoints();
    app.MapClientNoteEndpoints();
    app.MapWaitlistEndpoints();
    app.MapBookingDraftEndpoints();
    app.MapBoothRentEndpoints();
    app.MapGiftCardEndpoints();
    app.MapPackageEndpoints();
    app.MapExternalApiEndpoints();

    app.Run();
}
catch (Exception ex) when (ex is not HostAbortedException)
{
    Log.Fatal(ex, "Application startup failed");
    // Non-zero, or the migration Job "completes" after a failed setup and CD carries on: on staging
    // the recurring-job registration timed out on every deploy from 26 to 28 Oct while CD stayed green.
    Environment.ExitCode = 1;
}
finally
{
    Log.CloseAndFlush();
}

static async Task SeedRolesAsync(WebApplication app)
{
    using IServiceScope scope = app.Services.CreateScope();
    RoleManager<IdentityRole> roleManager =
        scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

    foreach (string role in new[] { "client", "artist", "owner", "admin" })
    {
        if (!await roleManager.RoleExistsAsync(role))
            await roleManager.CreateAsync(new IdentityRole(role));
    }
}

public partial class Program { }
