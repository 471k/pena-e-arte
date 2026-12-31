using MediatR;
using Pena_e_Arte.Application.Auth.TwoStep;
using Pena_e_Arte.Application.Billing.BillingDetails;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Legal.Commands;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Application.Support.Commands;
using Pena_e_Arte.Application.Support.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.API.Endpoints;

public static class PlatformEndpoints
{
    public static void MapPlatformEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/platform")
            .RequireAuthorization("AdminOnly");

        group.MapGet("stats", GetStats);
        // W7: the admin's plan catalogue, retired plans included, with subscriber counts.
        // Owners read GET /api/v1/billing/plans, which has neither.
        group.MapGet("plans", GetPlans);
        // W1 S2: the POK plans of the active merchant (prefixes only) and the run that creates the missing ones.
        group.MapGet("pok/plans", GetPokPlans);
        group.MapPost("pok/plans/provision", ProvisionPokPlans).RequireRateLimiting("billing");
        // HLP (RUN6): what Provision would create and what it would link, for the confirmation (reads POK, writes nothing).
        group.MapGet("pok/plans/provision-preview", GetPokProvisionPreview).RequireRateLimiting("billing");
        group.MapGet("studios/{studioId:guid}/summary", GetStudioSummary);
        // D08: the studio dropdowns' options (id, name, active), never the wide studio rows.
        group.MapGet("studios/options", GetStudioOptions);
        // D08: the admin studio list, filtered, sorted and paged in SQL (never the whole table). A POST with the
        // parameters in the body, so the search text (possibly a person's name) is never in a URL.
        group.MapPost("studios/search", SearchStudios);
        group.MapGet("mrr-history", GetMrrHistory);
        group.MapGet("mrr-movements", GetMrrMovements);
        group.MapGet("revenue-retention", GetRevenueRetention);
        group.MapGet("subscriptions", GetSubscriptions);
        group.MapPost("subscriptions/backfill-billed-amounts", BackfillSubscriptionBilledAmounts);
        group.MapPost("subscriptions/backfill-revenue-ledger", BackfillRevenueLedger);
        // RUN10: files uploaded before private storage; counts only, audited unless it is a dry run.
        group.MapPost("storage/move-to-private", MoveFilesToPrivateStorage);
        // W1 S3: read the studio's POK subscription from POK and apply POK's state (audited).
        group.MapPost("subscriptions/{studioId:guid}/pok-sync", ResyncPokSubscription).RequireRateLimiting("billing");
        group.MapPatch("subscriptions/{studioId:guid}/trial", ExtendTrial);
        group.MapPost("studios/{studioId:guid}/subscription/activate", ActivateSubscriptionManually);
        // RUN17: the studio's business details for the tax invoice, for the activation form (last 3 of a personal number).
        group.MapGet("studios/{studioId:guid}/billing-details", GetStudioBillingDetails);
        group.MapPost("studios/{studioId:guid}/subscription/dunning-exclusion", SetDunningExclusion);
        group.MapPatch("subscriptions/{studioId:guid}/cancel", CancelSubscription);
        group.MapGet("studios/{studioId:guid}/subscription/cancel-quote", GetCancellationQuote);
        group.MapGet("refunds/failed", GetFailedRefunds);
        // W1 S4b: refunds owed by bank transfer ("ToPay") and paid in the last 90 days ("Paid"); mark one paid.
        group.MapGet("refunds", GetRefunds);
        group.MapPost("refunds/{refundId:guid}/mark-paid", MarkRefundPaid);
        // #596 (d): the launch-offer step-up list (read-only), optionally one state, paged.
        group.MapGet("launch-offer/step-ups", GetLaunchOfferStepUps);
        // RUN17 (D3-D6): fiscal invoices to issue on SelfCare; record or edit the NIVF; mark one (not) needed.
        group.MapGet("invoices-to-issue", GetInvoicesToIssue);
        group.MapGet("invoices-to-issue/count", GetInvoicesToIssueCount);
        group.MapPost("invoices-to-issue/{kind}/{sourceId:guid}/nivf", RecordFiscalInvoice);
        group.MapPut("invoices-to-issue/{kind}/{sourceId:guid}/nivf", EditFiscalInvoice);
        group.MapPut("invoices-to-issue/{kind}/{sourceId:guid}/needed", SetFiscalInvoiceNeeded);
        group.MapGet("referral-codes", GetReferralCodes);
        group.MapPatch("referral-codes/{id:guid}/deactivate", DeactivateReferralCode);
        group.MapPost("studios/{studioId:guid}/referral-codes", GenerateReferralCodeForStudio);
        group.MapPatch("referral-codes/{id:guid}/reactivate", ReactivateReferralCode);
        group.MapDelete("referral-codes/{id:guid}", DeleteReferralCode);
        group.MapGet("reports/industry", GetIndustryReports);
        group.MapPost("reports/industry/trigger", TriggerIndustryReport);
        group.MapPost("reports/owner-monthly/{month}/rerun", RerunOwnerMonthlyReports);
        group.MapGet("plan-usage-report", GetPlanUsageReport);
        group.MapGet("help-search-insights", GetHelpSearchInsights);
        // PRIVACY-NOTICE: how far the notice before a legal text changes is (counts only). NOTICE-SEND-AGAIN: accounts whose
        // tries are used up get them back; the job sends, inside the daily limits.
        group.MapGet("policy-notices", GetPolicyNoticeProgress);
        group.MapPost("policy-notices/send-again", SendPolicyNoticeAgain);
        group.MapGet("audit-log", GetAuditLog);
        group.MapGet("audit-log/vocabulary", GetAuditLogVocabulary);
        group.MapGet("traffic/live", GetLiveTrafficSnapshot);
        group.MapGet("traffic/history", GetTrafficHistory);
        group.MapGet("traffic/breakdown", GetTrafficBreakdown);
        // PB5: the admin Health page (counts only, cached 30 s). Limited per IP like the public reads, because an uncached
        // call runs a dozen counts and Hangfire's monitoring reads; the page polls every 60 s.
        group.MapGet("health", GetPlatformHealth).RequireRateLimiting("public-read");

        // Support Impersonation — see docs/claude/architecture.md Decisions Log.
        group.MapPost("studios/{studioId:guid}/impersonate", StartImpersonation);
        // AUTH-SECOND-STEP: an owner who lost the phone and the recovery codes.
        group.MapPost("studios/{studioId:guid}/owner-two-step/turn-off", TurnOffOwnerTwoStep);
        group.MapPost("impersonation-sessions/{sessionId:guid}/end", EndImpersonationSession);
        group.MapGet("impersonation-sessions", GetImpersonationSessions);
    }

    private static async Task<IResult> GetPlatformHealth(
        ISender mediator,
        CancellationToken ct)
    {
        PlatformHealthResponse result = await mediator.Send(new GetPlatformHealthQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStats(
        ISender mediator,
        CancellationToken ct)
    {
        PlatformStatsResponse result = await mediator.Send(new GetPlatformStatsQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPokPlans(
        ISender mediator,
        CancellationToken ct)
    {
        PokPlansOverviewResponse result = await mediator.Send(new GetPokPlansOverviewQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPokProvisionPreview(
        ISender mediator,
        CancellationToken ct)
    {
        PokProvisionPreviewResponse result = await mediator.Send(new GetPokProvisionPreviewQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ProvisionPokPlans(
        ISender mediator,
        CancellationToken ct)
    {
        PokProvisionResultResponse result = await mediator.Send(new ProvisionPokPlansCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPlans(
        ISender mediator,
        CancellationToken ct)
    {
        List<PlanResponse> result = await mediator.Send(new GetPlatformPlansQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioOptions(
        ISender mediator,
        CancellationToken ct)
    {
        List<PlatformStudioOptionResponse> result =
            await mediator.Send(new GetPlatformStudioOptionsQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> SearchStudios(
        AdminStudioListRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        AdminStudioListResponse result = await mediator.Send(new GetAdminStudioListQuery(
            request.Search, request.Status, request.Plan, request.Sort, request.Page,
            request.PageSize ?? GetAdminStudioListQuery.DefaultPageSize, request.Focus), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioSummary(
        Guid studioId,
        ISender mediator,
        CancellationToken ct)
    {
        AdminStudioSummaryResponse result =
            await mediator.Send(new GetAdminStudioSummaryQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMrrHistory(
        ISender mediator,
        int? months,
        CancellationToken ct)
    {
        List<MrrDataPointResponse> result =
            await mediator.Send(new GetMrrHistoryQuery(Math.Clamp(months ?? 12, 1, 24)), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetMrrMovements(
        ISender mediator,
        int? months,
        CancellationToken ct)
    {
        List<MrrMovementsDataPointResponse> result =
            await mediator.Send(new GetMrrMovementsQuery(Math.Clamp(months ?? 12, 1, 24)), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetRevenueRetention(
        ISender mediator,
        CancellationToken ct)
    {
        RevenueRetentionResponse result = await mediator.Send(new GetRevenueRetentionQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetSubscriptions(
        ISender mediator,
        CancellationToken ct,
        Guid? studioId = null)
    {
        List<PlatformSubscriptionResponse> result =
            await mediator.Send(new GetPlatformSubscriptionsQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> BackfillSubscriptionBilledAmounts(
        ISender mediator,
        CancellationToken ct)
    {
        BackfillSubscriptionBilledAmountsResponse result =
            await mediator.Send(new BackfillSubscriptionBilledAmountsCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> BackfillRevenueLedger(
        ISender mediator,
        CancellationToken ct)
    {
        BackfillRevenueLedgerResponse result = await mediator.Send(new BackfillRevenueLedgerCommand(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> MoveFilesToPrivateStorage(
        MoveFilesToPrivateStorageRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        StorageMoveResponse result = await mediator.Send(new MoveFilesToPrivateStorageCommand(request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ExtendTrial(
        Guid studioId,
        ExtendTrialRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ExtendTrialCommand(studioId, request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetReferralCodes(
        ISender mediator,
        CancellationToken ct,
        Guid? studioId = null)
    {
        List<PlatformReferralCodeResponse> result =
            await mediator.Send(new GetPlatformReferralCodesQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> DeactivateReferralCode(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new DeactivateReferralCodeCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> ActivateSubscriptionManually(
        Guid studioId,
        ActivateSubscriptionManuallyRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionResponse result = await mediator.Send(
            new ActivateSubscriptionManuallyCommand(studioId, request.PlanId, request.Note, request.BillingDetails, request.PaymentMethod,
                request.ExpectedPeriodEnd), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetStudioBillingDetails(Guid studioId, ISender mediator, CancellationToken ct)
    {
        BillingDetailsResponse result = await mediator.Send(new GetStudioBillingDetailsQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ResyncPokSubscription(Guid studioId, ISender mediator, CancellationToken ct)
    {
        PokResyncResponse result = await mediator.Send(new ResyncPokSubscriptionCommand(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> SetDunningExclusion(
        Guid studioId,
        SetDunningExclusionRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new SetDunningExclusionCommand(studioId, request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> CancelSubscription(
        Guid studioId,
        CancelSubscriptionRequest? request,
        ISender mediator,
        CancellationToken ct)
    {
        // The override is validated by name in CancelSubscriptionValidator (422 for an unknown value), not parsed here.
        AdminCancellationConfirmation? confirmed = request is null
            ? null
            : new AdminCancellationConfirmation(request.ConfirmedStatus, request.ConfirmedInvoiceId, request.ConfirmedRefundAmount);
        await mediator.Send(new CancelSubscriptionCommand(studioId, request?.Override, request?.Reason, confirmed), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetCancellationQuote(
        Guid studioId,
        ISender mediator,
        CancellationToken ct)
    {
        AdminCancellationQuoteResponse result = await mediator.Send(new GetAdminCancellationQuoteQuery(studioId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetRefunds(
        string? tab,
        ISender mediator,
        CancellationToken ct)
    {
        SubscriptionRefundsResponse result = await mediator.Send(
            new GetSubscriptionRefundsQuery(tab ?? GetSubscriptionRefundsQuery.ToPay), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> MarkRefundPaid(
        Guid refundId,
        MarkRefundPaidRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new MarkRefundPaidCommand(refundId, request.Reference ?? string.Empty), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetInvoicesToIssue(
        ISender mediator, CancellationToken ct, string? status = null, string? month = null)
    {
        InvoicesToIssueResponse result = await mediator.Send(new GetInvoicesToIssueQuery(status, month), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetInvoicesToIssueCount(ISender mediator, CancellationToken ct)
    {
        InvoicesToIssueCountResponse result = await mediator.Send(new GetInvoicesToIssueCountQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> RecordFiscalInvoice(
        string kind, Guid sourceId, RecordFiscalInvoiceRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new RecordFiscalInvoiceCommand(kind, sourceId, request.Nivf ?? string.Empty, request.IssuedOn), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> EditFiscalInvoice(
        string kind, Guid sourceId, RecordFiscalInvoiceRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new EditFiscalInvoiceCommand(kind, sourceId, request.Nivf ?? string.Empty, request.IssuedOn), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> SetFiscalInvoiceNeeded(
        string kind, Guid sourceId, SetFiscalInvoiceNeededRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new SetFiscalInvoiceNeededCommand(kind, sourceId, request.Needed, request.Reason), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetLaunchOfferStepUps(
        ISender mediator,
        CancellationToken ct,
        string? state = null,
        int page = 1,
        int pageSize = 20)
    {
        LaunchOfferStepUpsResponse result = await mediator.Send(new GetLaunchOfferStepUpsQuery(state, page, pageSize), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetFailedRefunds(
        ISender mediator,
        CancellationToken ct)
    {
        FailedSubscriptionRefundsResponse result = await mediator.Send(new GetFailedSubscriptionRefundsQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GenerateReferralCodeForStudio(
        Guid studioId,
        GenerateReferralCodeForStudioRequest? request,
        ISender mediator,
        CancellationToken ct)
    {
        PlatformReferralCodeResponse result =
            await mediator.Send(new AdminGenerateReferralCodeCommand(studioId, request?.ExpiresAt), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> ReactivateReferralCode(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new ReactivateReferralCodeCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteReferralCode(
        Guid id,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new DeleteReferralCodeCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetIndustryReports(
        ISender mediator,
        CancellationToken ct)
    {
        IReadOnlyList<IndustryReportSummaryResponse> result =
            await mediator.Send(new GetIndustryReportsQuery(), ct);
        return Results.Ok(result);
    }

    // W6: recompute one ended month's owner summaries (yyyy-MM), overwriting; audited, never emails.
    private static async Task<IResult> RerunOwnerMonthlyReports(
        string month,
        ISender mediator,
        CancellationToken ct)
    {
        OwnerMonthlyRerunResponse result = await mediator.Send(new RerunOwnerMonthlyReportsCommand(month), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> TriggerIndustryReport(
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new TriggerIndustryReportCommand(), ct);
        return Results.Accepted();
    }

    private static async Task<IResult> GetPlanUsageReport(
        ISender mediator,
        CancellationToken ct)
    {
        PlanUsageReportResponse result = await mediator.Send(new GetPlanUsageReportQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetHelpSearchInsights(
        ISender mediator,
        CancellationToken ct,
        int? days = null)
    {
        HelpSearchInsightsResponse result =
            await mediator.Send(new GetHelpSearchInsightsQuery(Math.Clamp(days ?? 30, 1, 365)), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetPolicyNoticeProgress(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetPolicyNoticeProgressQuery(), ct));

    private static async Task<IResult> SendPolicyNoticeAgain(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SendPolicyNoticeAgainCommand(), ct));

    private static async Task<IResult> GetAuditLog(
        ISender mediator,
        CancellationToken ct,
        string? action = null,
        string? targetType = null,
        DateTime? from = null,
        DateTime? to = null,
        int page = 1,
        int pageSize = 20,
        Guid? studioId = null,
        Guid? actorUserId = null)
    {
        AuditLogPageResponse result = await mediator.Send(
            new GetAuditLogQuery(action, targetType, from, to, page, pageSize, studioId, actorUserId), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetAuditLogVocabulary(ISender mediator, CancellationToken ct)
    {
        AuditLogVocabularyResponse result = await mediator.Send(new GetAuditLogVocabularyQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetLiveTrafficSnapshot(
        ISender mediator,
        CancellationToken ct)
    {
        LiveTrafficSnapshotResponse result = await mediator.Send(new GetLiveTrafficSnapshotQuery(), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetTrafficHistory(
        ISender mediator,
        CancellationToken ct,
        int? days = null)
    {
        // Range clamping is the handler's job (GetTrafficHistoryQuery.cs) — the sole source of
        // truth, so the bound only needs to change in one place.
        TrafficHistoryResponse result = await mediator.Send(new GetTrafficHistoryQuery(days ?? 30), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> GetTrafficBreakdown(
        ISender mediator,
        CancellationToken ct,
        int? days = null)
    {
        // Range clamping is the handler's job (GetTrafficBreakdownQuery.cs) — the sole source of
        // truth, so the bound only needs to change in one place.
        TrafficBreakdownResponse result = await mediator.Send(new GetTrafficBreakdownQuery(days ?? 30), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> TurnOffOwnerTwoStep(
        Guid studioId, TurnOffOwnerTwoStepRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new TurnOffOwnerTwoStepCommand(studioId, request), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> StartImpersonation(
        Guid studioId,
        StartImpersonationRequest request,
        ISender mediator,
        CancellationToken ct)
    {
        ImpersonationTokenResponse result =
            await mediator.Send(new StartImpersonationCommand(studioId, request), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> EndImpersonationSession(
        Guid sessionId,
        ISender mediator,
        CancellationToken ct)
    {
        await mediator.Send(new EndImpersonationSessionCommand(sessionId), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetImpersonationSessions(
        ISender mediator,
        CancellationToken ct,
        Guid? studioId = null,
        int page = 1,
        int pageSize = 20)
    {
        ImpersonationSessionPageResponse result =
            await mediator.Send(new GetImpersonationSessionsQuery(studioId, page, pageSize), ct);
        return Results.Ok(result);
    }
}
