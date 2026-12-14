using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Pena_e_Arte.API.Middleware;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.IntegrationTests.Middleware;

public class TenantMiddlewareTests
{
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ISubscriptionAccessService _subscriptions = Substitute.For<ISubscriptionAccessService>();
    // None of these tests carry an "imp" claim, so TenantMiddleware's impersonation gate
    // never dereferences this — a bare substitute is enough. See ImpersonationGateTests
    // for the gate's own dedicated coverage (allow-list + session-validity checks).
    private readonly IAppDbContext _db = Substitute.For<IAppDbContext>();
    private readonly Guid _studioId = Guid.NewGuid();

    public TenantMiddlewareTests()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(true));
        _subscriptions
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SubscriptionSnapshot?>(
                new SubscriptionSnapshot(SubscriptionStatus.Active, DateTime.UtcNow.AddDays(14), DateTime.UtcNow.AddDays(21))));
    }

    private TenantMiddleware CreateSut(RequestDelegate next) => new(next);

    // ------------------------------------------------------------------
    // Tenant identification
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_ValidTenantIdClaim_CallsSetTenantWithCorrectGuid()
    {
        DefaultHttpContext context = ContextWithTenant(_studioId);

        await CreateSut(_ => Task.CompletedTask).InvokeAsync(context, _tenant, _subscriptions, _db);

        _tenant.Received(1).SetTenant(_studioId);
    }

    [Fact]
    public async Task InvokeAsync_NoTenantIdClaim_DoesNotCallSetTenant()
    {
        DefaultHttpContext context = new();

        await CreateSut(_ => Task.CompletedTask).InvokeAsync(context, _tenant, _subscriptions, _db);

        _tenant.DidNotReceive().SetTenant(Arg.Any<Guid>());
    }

    [Fact]
    public async Task InvokeAsync_InvalidTenantIdClaim_DoesNotCallSetTenant()
    {
        DefaultHttpContext context = ContextWithClaim("tenant_id", "not-a-guid");

        await CreateSut(_ => Task.CompletedTask).InvokeAsync(context, _tenant, _subscriptions, _db);

        _tenant.DidNotReceive().SetTenant(Arg.Any<Guid>());
    }

    [Fact]
    public async Task InvokeAsync_EmptyTenantIdClaim_DoesNotCallSetTenant()
    {
        DefaultHttpContext context = ContextWithClaim("tenant_id", "");

        await CreateSut(_ => Task.CompletedTask).InvokeAsync(context, _tenant, _subscriptions, _db);

        _tenant.DidNotReceive().SetTenant(Arg.Any<Guid>());
    }

    [Fact]
    public async Task InvokeAsync_ValidTenantId_StillCallsNext()
    {
        DefaultHttpContext context = ContextWithTenant(_studioId);
        bool nextCalled = false;

        await CreateSut(_ => { nextCalled = true; return Task.CompletedTask; })
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        nextCalled.Should().BeTrue();
    }

    [Fact]
    public async Task InvokeAsync_NoClaim_StillCallsNext()
    {
        DefaultHttpContext context = new();
        bool nextCalled = false;

        await CreateSut(_ => { nextCalled = true; return Task.CompletedTask; })
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        nextCalled.Should().BeTrue();
    }

    // ------------------------------------------------------------------
    // Full-access scenarios
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_ActiveSubscription_AllowsWriteRequest()
    {
        SetupSnapshot(SubscriptionStatus.Active, DateTime.UtcNow.AddDays(-14), DateTime.UtcNow.AddDays(-7));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task InvokeAsync_TrialNotExpired_AllowsWriteRequest()
    {
        SetupSnapshot(SubscriptionStatus.Trialing, DateTime.UtcNow.AddDays(10), DateTime.UtcNow.AddDays(17));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task InvokeAsync_NoSubscriptionRecord_Throws()
    {
        _subscriptions
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SubscriptionSnapshot?>(null));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    // ------------------------------------------------------------------
    // Grace period — read-only
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_GracePeriod_GetRequest_AllowsRequest()
    {
        SetupSnapshot(SubscriptionStatus.GracePeriod, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(6));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/clients", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
    }

    // Regression guard (24 Nov): this IS the grace-period write gate, and it is correct. GracePeriod is the never-paid
    // window after a trial (TrialExpiryJob), writes are refused here, and ExceptionMiddleware maps this to 402.
    // SubscriptionAccessService.IsPassThrough only decides caching. See architecture.md, "Grace period: the write gate".
    [Fact]
    public async Task InvokeAsync_GracePeriod_PostRequest_ThrowsSubscriptionRequiredException()
    {
        SetupSnapshot(SubscriptionStatus.GracePeriod, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(6));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>()
            .WithMessage("*grace period*");
    }

    [Fact]
    public async Task InvokeAsync_GracePeriod_PutRequest_ThrowsSubscriptionRequiredException()
    {
        SetupSnapshot(SubscriptionStatus.GracePeriod, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(6));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/clients/1", "PUT");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    [Fact]
    public async Task InvokeAsync_GracePeriod_DeleteRequest_ThrowsSubscriptionRequiredException()
    {
        SetupSnapshot(SubscriptionStatus.GracePeriod, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(6));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments/1", "DELETE");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    // ------------------------------------------------------------------
    // Blocked scenarios (rules 4, 5, 6)
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_CancelledSubscription_FutureTrialDate_BlocksRequest()
    {
        // Regression: the old `now < TrialExpiresAt` check fired for any status, so a Cancelled
        // subscription whose trial date hadn't been cleaned up yet would pass through as allowed.
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(7), DateTime.UtcNow.AddDays(14));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    [Fact]
    public async Task InvokeAsync_CancelledSubscription_BlocksReadRequest()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-7));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>()
            .WithMessage("*expired*");
    }

    [Fact]
    public async Task InvokeAsync_CancelledSubscription_BlocksWriteRequest()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-7));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    [Fact]
    public async Task InvokeAsync_PastDueSubscription_BlocksAllRequests()
    {
        SetupSnapshot(SubscriptionStatus.PastDue, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(-23));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>()
            .WithMessage("*overdue*");
    }

    [Fact]
    public async Task InvokeAsync_PastDueSubscription_GetStudiosMe_BypassesEnforcement()
    {
        // Without this exemption, the owner's own PastDue banner (which sources its
        // subscriptionStatus/pastDueSince fields from this exact endpoint) could never load —
        // see SuspensionBanner.tsx / GetMyStudioQuery.
        SetupSnapshot(SubscriptionStatus.PastDue, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(-23));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task InvokeAsync_PastDueSubscription_PostStudiosMe_StillBlocked()
    {
        SetupSnapshot(SubscriptionStatus.PastDue, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(-23));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
    }

    // W1 S3 (D16): a POK-billed studio keeps full access while POK retries; Stripe past due keeps the 402 above.
    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("GET")]
    public async Task InvokeAsync_PokBilledPastDue_PassesEveryRequestIncludingWrites(string method)
    {
        _subscriptions
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SubscriptionSnapshot?>(new SubscriptionSnapshot(
                SubscriptionStatus.PastDue, null, DateTime.UtcNow.AddDays(-23), KeepsAccessWhenPastDue: true)));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", method);
        bool nextCalled = false;

        await CreateSut(_ => { nextCalled = true; return Task.CompletedTask; })
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        nextCalled.Should().BeTrue();
    }

    [Fact]
    public async Task InvokeAsync_StripePastDue_WriteStillBlocked()
    {
        SetupSnapshot(SubscriptionStatus.PastDue, DateTime.UtcNow.AddDays(-30), DateTime.UtcNow.AddDays(-23));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>().WithMessage("*overdue*");
    }

    [Fact]
    public async Task InvokeAsync_GracePeriodExpired_BlocksReadRequest()
    {
        // Grace period job hasn't run yet, but the dates show it should be suspended
        SetupSnapshot(SubscriptionStatus.GracePeriod, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-7));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>()
            .WithMessage("*expired*");
    }

    // ------------------------------------------------------------------
    // Bypass scenarios
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_AdminRole_BypassesEnforcement()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-14));
        DefaultHttpContext context = ContextWithTenantAndRole(_studioId, "admin", "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_BillingPath_BypassesEnforcement()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-14));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/billing/subscription", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_AuthPath_BypassesEnforcement()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-14));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/auth/login", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_WebhookPath_BypassesEnforcement()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-14));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/webhooks/pok/subscriptions", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_HealthPath_BypassesEnforcement()
    {
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-14));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/health", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    // ------------------------------------------------------------------
    // Suspension (checked before subscription)
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_ThrowsTenantSuspendedException()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<TenantSuspendedException>();
    }

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_DoesNotCheckSubscription()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/appointments", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<TenantSuspendedException>();
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    // ------------------------------------------------------------------
    // GET /api/v1/studios/me exemption (suspension visibility)
    // ------------------------------------------------------------------

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_GetStudiosMe_BypassesSuspensionCheck()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().NotThrowAsync();
        // Returns early after the suspension check — subscription is not evaluated.
        await _subscriptions.DidNotReceive()
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_CancelledSubscription_GetStudiosMe_StillEnforcesSubscription()
    {
        // The studios/me exemption only bypasses the *suspension* check for suspended studios.
        // An active studio with a cancelled subscription still hits subscription enforcement.
        SetupSnapshot(SubscriptionStatus.Cancelled, DateTime.UtcNow.AddDays(-21), DateTime.UtcNow.AddDays(-7));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "GET");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<SubscriptionRequiredException>();
        await _subscriptions.Received(1)
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_PostStudiosMe_StillBlocked()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "POST");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<TenantSuspendedException>();
    }

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_PutStudiosMe_StillBlocked()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "PUT");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<TenantSuspendedException>();
    }

    [Fact]
    public async Task InvokeAsync_SuspendedStudio_PatchStudiosMe_StillBlocked()
    {
        _subscriptions
            .IsStudioActiveAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(false));
        DefaultHttpContext context = ContextWithTenant(_studioId, "/api/v1/studios/me", "PATCH");

        Func<Task> act = () => CreateSut(_ => Task.CompletedTask)
            .InvokeAsync(context, _tenant, _subscriptions, _db);

        await act.Should().ThrowAsync<TenantSuspendedException>();
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private void SetupSnapshot(SubscriptionStatus status, DateTime trialExpiresAt, DateTime gracePeriodEnd) =>
        _subscriptions
            .GetSnapshotAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<SubscriptionSnapshot?>(
                new SubscriptionSnapshot(status, trialExpiresAt, gracePeriodEnd)));

    private static DefaultHttpContext ContextWithTenant(
        Guid studioId,
        string path = "/api/v1/appointments",
        string method = "GET")
    {
        DefaultHttpContext context = new();
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim("tenant_id", studioId.ToString())], "test"));
        context.Request.Path = path;
        context.Request.Method = method;
        return context;
    }

    private static DefaultHttpContext ContextWithTenantAndRole(
        Guid studioId,
        string role,
        string path = "/api/v1/appointments",
        string method = "GET")
    {
        DefaultHttpContext context = new();
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity(
                [new Claim("tenant_id", studioId.ToString()), new Claim(ClaimTypes.Role, role)],
                "test"));
        context.Request.Path = path;
        context.Request.Method = method;
        return context;
    }

    private static DefaultHttpContext ContextWithClaim(string type, string value)
    {
        DefaultHttpContext context = new();
        context.User = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(type, value)], "test"));
        return context;
    }
}
