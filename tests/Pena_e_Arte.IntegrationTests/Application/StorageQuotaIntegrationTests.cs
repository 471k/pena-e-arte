using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// Exercises the real StorageReconciliationJob -> Studio.StorageUsageBytes ->
/// PlanLimitService -> GetPresignedGuestUploadUrlHandler pipeline end to end (P1 #19).
/// IDistributedCache is a bare substitute (cache always misses, falls through to a real DB
/// read — PlanLimitService already handles a Redis-unavailable cache this way in production).
/// </summary>
[Collection("Database")]
public class StorageQuotaIntegrationTests(DatabaseFixture fixture)
{
    // E9 gap 1 (9 Dec 2026): over the cap a guest still gets the upload URL (never block a client); the owner is told.
    [Fact]
    public async Task StudioOverStorageQuota_AfterReconciliation_GuestPresignStillSucceeds_AndTheOwnerNoticeIsEnqueued()
    {
        Guid studioId = await SeedStudio();
        Guid planId = await SeedPlanWithStorageLimit(studioId, maxStorageGb: 1);

        IR2Service r2 = FakeStorage.Create();
        // 2 GiB of objects under this studio's prefix — over the 1 GB cap.
        r2.ListByPrefixAsync(StorageBucket.Public, $"{studioId}/", Arg.Any<CancellationToken>())
          .Returns([new R2ObjectInfo($"{studioId}/huge.png", DateTime.UtcNow, 2L * 1024 * 1024 * 1024)]);

        await using AppDbContext reconcileDb = fixture.CreateDbContext(Guid.Empty);
        StorageReconciliationJob job = new(reconcileDb, r2, NullLogger<StorageReconciliationJob>.Instance);
        await job.RunAsync();

        Studio studio = await SeedGuestStudio(studioId);

        await using AppDbContext handlerDb = fixture.CreateDbContext(Guid.Empty);
        PlanLimitService planLimits = new(handlerDb, TenantFor(studioId), Substitute.For<IDistributedCache>(), new UnlimitedSmsAllowance(), NullLogger<PlanLimitService>.Instance);
        IJobScheduler jobs = Substitute.For<IJobScheduler>();
        r2.GeneratePresignedUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
          .Returns(("upload-url", "public-url"));
        GetPresignedGuestUploadUrlHandler handler = new(handlerDb, r2, planLimits, jobs, NullLogger<GetPresignedGuestUploadUrlHandler>.Instance);

        PresignUploadResponse result = await handler.Handle(
            new GetPresignedGuestUploadUrlQuery(studio.Slug, new PresignGuestUploadRequest("image/png", "area", 1024)),
            default);

        result.UploadUrl.Should().Be("upload-url");
        jobs.Received(1).EnqueueStorageCapNotice(studioId);
        // The same studio's staff are still refused (the plain check the staff routes use).
        Func<Task> staff = () => planLimits.EnsureWithinLimitAsync(studioId, QuotaType.StorageBytes, default);
        await staff.Should().ThrowAsync<PlanLimitExceededException>();
        _ = planId;
    }

    [Fact]
    public async Task StudioUnderStorageQuota_AfterReconciliation_PresignSucceeds()
    {
        Guid studioId = await SeedStudio();
        await SeedPlanWithStorageLimit(studioId, maxStorageGb: 10);

        IR2Service r2 = FakeStorage.Create();
        r2.ListByPrefixAsync(StorageBucket.Public, $"{studioId}/", Arg.Any<CancellationToken>())
          .Returns([new R2ObjectInfo($"{studioId}/small.png", DateTime.UtcNow, 1024)]);
        r2.GeneratePresignedUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
          .Returns(("upload-url", "public-url"));

        await using AppDbContext reconcileDb = fixture.CreateDbContext(Guid.Empty);
        StorageReconciliationJob job = new(reconcileDb, r2, NullLogger<StorageReconciliationJob>.Instance);
        await job.RunAsync();

        Studio studio = await SeedGuestStudio(studioId);

        await using AppDbContext handlerDb = fixture.CreateDbContext(Guid.Empty);
        PlanLimitService planLimits = new(handlerDb, TenantFor(studioId), Substitute.For<IDistributedCache>(), new UnlimitedSmsAllowance(), NullLogger<PlanLimitService>.Instance);
        GetPresignedGuestUploadUrlHandler handler = new(handlerDb, r2, planLimits, Substitute.For<IJobScheduler>(), NullLogger<GetPresignedGuestUploadUrlHandler>.Instance);

        PresignUploadResponse result = await handler.Handle(
            new GetPresignedGuestUploadUrlQuery(studio.Slug, new PresignGuestUploadRequest("image/png", "area", 1024)),
            default);

        result.UploadUrl.Should().Be("upload-url");
    }

    // E9 gap 1: the owner notice through the real tenant filter (the job sets the studio as tenant): once per UTC day
    // per studio, and one studio's notice never stops another's.
    [Fact]
    public async Task StorageCapNoticeJob_EmailsEachOwnerOncePerDay()
    {
        Guid studioA = await SeedStudio();
        Guid studioB = await SeedStudio();
        string ownerA = (await SeedGuestStudio(studioA)).OwnerEmail;
        string ownerB = (await SeedGuestStudio(studioB)).OwnerEmail;
        INotificationService notifications = Substitute.For<INotificationService>();
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");

        async Task RunAsync(Guid studioId)
        {
            CurrentTenantService tenant = new();
            await using AppDbContext db = fixture.CreateDbContext(tenant);
            await new StorageCapNoticeJob(db, notifications, settings, tenant, TimeProvider.System,
                NullLogger<StorageCapNoticeJob>.Instance).SendAsync(studioId);
        }

        await RunAsync(studioA);
        await RunAsync(studioA);
        await RunAsync(studioB);

        await notifications.Received(1).SendEmailAsync(ownerA, StorageCapNoticeJob.Subject, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await notifications.Received(1).SendEmailAsync(ownerB, StorageCapNoticeJob.Subject, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await using AppDbContext verify = fixture.CreateDbContext(studioA);
        (await verify.NotificationLogs.CountAsync(n => n.Subject == StorageCapNoticeJob.Subject)).Should().Be(1);
    }

    // ── Helpers ─────────────────────────────────────────────────────────────────

    private async Task<Guid> SeedStudio()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = "Storage Quota Test Studio",
            Slug = ("sq-" + Guid.NewGuid().ToString("N"))[..20],
            City = "Porto",
            OwnerEmail = $"sq{Guid.NewGuid():N}@test.com",
            IsActive = true,
            IsPublished = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(14),
        };
        db.Studios.Add(studio);
        await db.SaveChangesAsync();
        return studio.Id;
    }

    /// <summary>Re-fetches the seeded studio (for its slug) after the reconciliation job's
    /// SaveChangesAsync may have touched the row via a different context instance.</summary>
    private async Task<Studio> SeedGuestStudio(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return (await db.Studios.FindAsync(studioId))!;
    }

    private async Task<Guid> SeedPlanWithStorageLimit(Guid studioId, int maxStorageGb)
    {
        await using AppDbContext db = fixture.CreateDbContext(studioId);
        Plan plan = new() { Name = "Storage Test Plan", MaxStorageGb = maxStorageGb };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        db.Plans.Add(plan);
        db.Subscriptions.Add(new Subscription { StudioId = studioId, PlanId = plan.Id });
        await db.SaveChangesAsync();
        return plan.Id;
    }

    private static ICurrentTenant TenantFor(Guid studioId)
    {
        CurrentTenantService t = new();
        t.SetTenant(studioId);
        return t;
    }
}
