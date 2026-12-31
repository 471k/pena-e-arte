import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type {
  ManualPaymentMethod,
  MrrDataPoint,
  MrrMovementsDataPoint,
  RevenueRetentionResponse,
  BackfillBilledAmountsResponse,
  BackfillRevenueLedgerResponse,
  MoveFilesToPrivateStorageRequest,
  StorageMoveResponse,
  PlatformStatsResponse,
  PlatformSubscriptionResponse,
  PlatformStudioOption,
  AdminStudioListResponse,
  AdminStudioListParams,
  PlatformReferralCodeResponse,
  IndustryReportSummary,
  AdminStudioSummaryResponse,
  PlanUsageReportResponse,
  HelpSearchInsightsResponse,
  PolicyNoticeProgress,
  PolicyNoticeSentAgain,
  SupportFigures,
  SupportFiguresPeriod,
  AuditLogPageResponse,
  AuditLogQueryParams,
  AuditLogVocabularyResponse,
  LiveTrafficSnapshotResponse,
  TrafficHistoryResponse,
  TrafficBreakdownResponse,
  ImpersonationTokenResponse,
  ImpersonationSessionPageResponse,
  AdminCancellationQuoteResponse,
  CancelSubscriptionArgs,
  FailedSubscriptionRefundsResponse,
  RefundTab,
  SubscriptionRefundsResponse,
  PokResyncResponse,
  LaunchOfferStepUpsResponse,
  LaunchOfferStepUpsQueryParams,
  InvoicesToIssueResponse,
  InvoicesToIssueCount,
  InvoicesToIssueParams,
  RecordFiscalInvoiceArgs,
  SetFiscalInvoiceNeededArgs,
  PlatformHealthResponse,
} from "./platform.types";
import type { BillingDetailsResponse, SubscriptionResponse, UpdateBillingDetailsRequest } from "@/features/billing/billing.types";

export const platformApi = createApi({
  reducerPath: "platformApi",
  baseQuery,
  tagTypes: ["PlatformStats", "PlatformSubscription", "PlatformReferral", "IndustryReport", "MrrHistory", "AdminStudioSummary", "PlanUsageReport", "AuditLog", "LiveTraffic", "TrafficHistory", "TrafficBreakdown", "ImpersonationSession", "CancellationQuote", "FailedRefunds", "Refunds", "PlatformStudioOptions", "AdminStudioList", "LaunchOfferStepUps", "PlatformHealth", "StudioBillingDetails", "InvoicesToIssue"],
  endpoints: (builder) => ({
    getPlatformStats: builder.query<PlatformStatsResponse, void>({
      query: () => "platform/stats",
      providesTags: ["PlatformStats"],
    }),
    getAdminStudioSummary: builder.query<AdminStudioSummaryResponse, string>({
      query: (studioId) => `platform/studios/${studioId}/summary`,
      providesTags: (_result, _err, studioId) => [{ type: "AdminStudioSummary", id: studioId }],
    }),
    getMrrHistory: builder.query<MrrDataPoint[], number | void>({
      query: (months) => months ? `platform/mrr-history?months=${months}` : "platform/mrr-history",
      providesTags: ["MrrHistory"],
    }),
    getMrrMovements: builder.query<MrrMovementsDataPoint[], number | void>({
      query: (months) => months ? `platform/mrr-movements?months=${months}` : "platform/mrr-movements",
      providesTags: ["MrrHistory"],
    }),
    getRevenueRetention: builder.query<RevenueRetentionResponse, void>({
      query: () => "platform/revenue-retention",
      providesTags: ["MrrHistory"],
    }),
    // One-time, idempotent data backfills (Batch 2b / Batch 3b). Both change what the dashboard's
    // revenue figures read, so they invalidate the same tags a subscription change would.
    backfillBilledAmounts: builder.mutation<BackfillBilledAmountsResponse, void>({
      query: () => ({ url: "platform/subscriptions/backfill-billed-amounts", method: "POST" }),
      invalidatesTags: ["PlatformStats", "MrrHistory", "PlatformSubscription"],
    }),
    backfillRevenueLedger: builder.mutation<BackfillRevenueLedgerResponse, void>({
      query: () => ({ url: "platform/subscriptions/backfill-revenue-ledger", method: "POST" }),
      invalidatesTags: ["MrrHistory"],
    }),
    // RUN10: files uploaded before private storage. The reports list reads both buckets, so it is refetched.
    moveFilesToPrivateStorage: builder.mutation<StorageMoveResponse, MoveFilesToPrivateStorageRequest>({
      query: (body) => ({ url: "platform/storage/move-to-private", method: "POST", body }),
      invalidatesTags: ["IndustryReport"],
    }),
    // Every studio as { id, name, isActive }, ordered by name: the studio dropdowns' options (D08).
    // Never paged: a select of names stays small, and it needs its "All studios" choice.
    getPlatformStudioOptions: builder.query<PlatformStudioOption[], void>({
      query: () => "platform/studios/options",
      providesTags: ["PlatformStudioOptions"],
    }),
    // The admin studio list, one page at a time: search, filters, sort and paging resolve on the server (D08).
    // A query sent as POST with a body, so the search text (possibly a person's name) is never in a URL, not even
    // the API's. "PlatformSubscription" so the subscription actions (extend, activate, cancel, dunning) refresh it,
    // as they refreshed the subscriptions it used to merge; "AdminStudioList" for suspend and reinstate (studiosApi).
    getAdminStudioList: builder.query<AdminStudioListResponse, AdminStudioListParams>({
      query: (params) => ({
        url: "platform/studios/search",
        method: "POST",
        body: Object.fromEntries(Object.entries(params).filter(([, v]) => v !== undefined && v !== "")),
      }),
      providesTags: ["PlatformSubscription", "AdminStudioList"],
    }),
    // Every studio's subscription, or one studio's with { studioId } (the detail page, D08).
    getPlatformSubscriptions: builder.query<PlatformSubscriptionResponse[], { studioId?: string } | void>({
      query: (arg) => ({ url: "platform/subscriptions", params: arg?.studioId ? { studioId: arg.studioId } : undefined }),
      providesTags: ["PlatformSubscription"],
    }),
    extendTrial: builder.mutation<void, { studioId: string; additionalDays: number }>({
      query: ({ studioId, additionalDays }) => ({
        url: `platform/subscriptions/${studioId}/trial`,
        method: "PATCH",
        body: { additionalDays },
      }),
      invalidatesTags: ["PlatformSubscription", "PlatformStats"],
    }),
    getIndustryReports: builder.query<IndustryReportSummary[], void>({
      query: () => "platform/reports/industry",
      providesTags: ["IndustryReport"],
    }),
    triggerIndustryReport: builder.mutation<void, void>({
      query: () => ({
        url:    "platform/reports/industry/trigger",
        method: "POST",
      }),
      // No cache invalidation — the Hangfire job is async and takes minutes.
      // The page will show a "Queued" confirmation; the user refreshes manually.
    }),
    // Every referral code, or one studio's with { studioId } (the detail page, D08).
    getPlatformReferralCodes: builder.query<PlatformReferralCodeResponse[], { studioId?: string } | void>({
      query: (arg) => ({ url: "platform/referral-codes", params: arg?.studioId ? { studioId: arg.studioId } : undefined }),
      providesTags: ["PlatformReferral"],
    }),
    deactivateReferralCode: builder.mutation<void, string>({
      query: (id) => ({
        url: `platform/referral-codes/${id}/deactivate`,
        method: "PATCH",
      }),
      invalidatesTags: ["PlatformReferral"],
    }),
    generateReferralCodeForStudio: builder.mutation<
      PlatformReferralCodeResponse,
      { studioId: string; expiresAt?: string }
    >({
      query: ({ studioId, expiresAt }) => ({
        url:    `platform/studios/${studioId}/referral-codes`,
        method: "POST",
        body:   expiresAt ? { expiresAt } : undefined,
      }),
      invalidatesTags: ["PlatformReferral", "PlatformStats"],
    }),
    reactivateReferralCode: builder.mutation<void, string>({
      query: (id) => ({
        url:    `platform/referral-codes/${id}/reactivate`,
        method: "PATCH",
      }),
      invalidatesTags: ["PlatformReferral"],
    }),
    deleteReferralCode: builder.mutation<void, string>({
      query: (id) => ({
        url:    `platform/referral-codes/${id}`,
        method: "DELETE",
      }),
      invalidatesTags: ["PlatformReferral"],
    }),
    activateSubscriptionManually: builder.mutation<
      SubscriptionResponse,
      // RUN17 (D1): billingDetails is what the admin entered or confirmed for the tax invoice.
      // RUN18 add-on: paymentMethod is required for a paid plan (cash: invoice at once; bank transfer: within 72 hours).
      // CASH-PLANS: expectedPeriodEnd is the period end the form showed, as the server sent it (null: no subscription).
      // When it no longer matches, nothing is recorded: a payment sent twice counts once.
      {
        studioId: string; planId: string; note?: string; billingDetails?: UpdateBillingDetailsRequest;
        paymentMethod?: ManualPaymentMethod; expectedPeriodEnd: string | null;
      }
    >({
      query: ({ studioId, ...body }) => ({
        url:    `platform/studios/${studioId}/subscription/activate`,
        method: "POST",
        body,
      }),
      invalidatesTags: (_result, _err, { studioId }) =>
        ["PlatformSubscription", "PlatformStats", "InvoicesToIssue", { type: "StudioBillingDetails", id: studioId }],
    }),
    // RUN17: a studio's business details for the activation form (last three characters of a personal number only).
    getStudioBillingDetails: builder.query<BillingDetailsResponse, string>({
      query: (studioId) => `platform/studios/${studioId}/billing-details`,
      providesTags: (_result, _err, studioId) => [{ type: "StudioBillingDetails", id: studioId }],
    }),
    // D03: what cancelling will do, read fresh every time the review opens (never from cache: it is the figure the
    // admin confirms, and the server refuses a cancel whose figure has moved).
    getCancellationQuote: builder.query<AdminCancellationQuoteResponse, string>({
      query: (studioId) => `platform/studios/${studioId}/subscription/cancel-quote`,
      providesTags: (_result, _err, studioId) => [{ type: "CancellationQuote", id: studioId }],
      keepUnusedDataFor: 0,
    }),
    cancelSubscription: builder.mutation<void, CancelSubscriptionArgs>({
      query: ({ studioId, override: overrideRule, reason, confirmed }) => ({
        url:    `platform/subscriptions/${studioId}/cancel`,
        method: "PATCH",
        // The override and reason only when overriding (the formula is the default); the reviewed consequence always.
        body: {
          override: overrideRule ?? null,
          reason:   overrideRule ? reason : null,
          confirmedStatus:       confirmed.status,
          confirmedInvoiceId:    confirmed.invoiceId,
          confirmedRefundAmount: confirmed.refundAmount,
        },
      }),
      invalidatesTags: (_result, _err, { studioId }) => [
        "PlatformSubscription", "PlatformStats", "FailedRefunds", "Refunds",
        { type: "AdminStudioSummary", id: studioId }, { type: "CancellationQuote", id: studioId },
      ],
    }),
    // D07: failed yearly-cancellation refunds across all studios, newest first.
    getFailedRefunds: builder.query<FailedSubscriptionRefundsResponse, void>({
      query: () => "platform/refunds/failed",
      providesTags: ["FailedRefunds"],
    }),
    // W1 S4b: refunds owed by bank transfer (ToPay) and paid in the last 90 days (Paid).
    getRefunds: builder.query<SubscriptionRefundsResponse, RefundTab>({
      query: (tab) => `platform/refunds?tab=${tab}`,
      providesTags: (_result, _err, tab) => [{ type: "Refunds", id: tab }],
    }),
    // #596 (d): the launch-offer step-up list (read-only), optionally one state, paged.
    getLaunchOfferStepUps: builder.query<LaunchOfferStepUpsResponse, LaunchOfferStepUpsQueryParams>({
      query: (params) => ({ url: "platform/launch-offer/step-ups", params }),
      providesTags: ["LaunchOfferStepUps"],
    }),
    // RUN17 (D3-D6): fiscal invoices to issue on SelfCare, the menu badge, and the admin's NIVF records.
    getInvoicesToIssue: builder.query<InvoicesToIssueResponse, InvoicesToIssueParams>({
      query: (params) => ({ url: "platform/invoices-to-issue", params }),
      providesTags: ["InvoicesToIssue"],
    }),
    getInvoicesToIssueCount: builder.query<InvoicesToIssueCount, void>({
      query: () => "platform/invoices-to-issue/count",
      providesTags: ["InvoicesToIssue"],
    }),
    recordFiscalInvoice: builder.mutation<void, RecordFiscalInvoiceArgs>({
      query: ({ kind, sourceId, nivf, issuedOn }) => ({
        url: `platform/invoices-to-issue/${kind}/${sourceId}/nivf`, method: "POST", body: { nivf, issuedOn },
      }),
      invalidatesTags: ["InvoicesToIssue"],
    }),
    editFiscalInvoice: builder.mutation<void, RecordFiscalInvoiceArgs>({
      query: ({ kind, sourceId, nivf, issuedOn }) => ({
        url: `platform/invoices-to-issue/${kind}/${sourceId}/nivf`, method: "PUT", body: { nivf, issuedOn },
      }),
      invalidatesTags: ["InvoicesToIssue"],
    }),
    setFiscalInvoiceNeeded: builder.mutation<void, SetFiscalInvoiceNeededArgs>({
      query: ({ kind, sourceId, needed, reason }) => ({
        url: `platform/invoices-to-issue/${kind}/${sourceId}/needed`, method: "PUT", body: { needed, reason: reason ?? null },
      }),
      invalidatesTags: ["InvoicesToIssue"],
    }),
    // W1 S4b: record that an owed refund was paid by bank transfer (audited). The reference is the transfer's own.
    markRefundPaid: builder.mutation<void, { refundId: string; reference: string }>({
      query: ({ refundId, reference }) => ({ url: `platform/refunds/${refundId}/mark-paid`, method: "POST", body: { reference } }),
      invalidatesTags: ["Refunds", "PlatformStats", "AdminStudioSummary"],
    }),
    // W1 S3: read the studio's POK subscription from POK and apply POK's state now (audited).
    resyncPokSubscription: builder.mutation<PokResyncResponse, { studioId: string }>({
      query: ({ studioId }) => ({ url: `platform/subscriptions/${studioId}/pok-sync`, method: "POST" }),
      invalidatesTags: ["PlatformSubscription"],
    }),
    setDunningExclusion: builder.mutation<void, { studioId: string; excluded: boolean }>({
      query: ({ studioId, excluded }) => ({
        url:    `platform/studios/${studioId}/subscription/dunning-exclusion`,
        method: "POST",
        body:   { excluded },
      }),
      invalidatesTags: ["PlatformSubscription"],
    }),
    getPlanUsageReport: builder.query<PlanUsageReportResponse, void>({
      query: () => "platform/plan-usage-report",
      providesTags: ["PlanUsageReport"],
    }),
    getHelpSearchInsights: builder.query<HelpSearchInsightsResponse, { days?: number } | void>({
      query: (args) => `platform/help-search-insights${args?.days ? `?days=${args.days}` : ""}`,
      providesTags: ["PlatformStats"],
    }),
    getPolicyNoticeProgress: builder.query<PolicyNoticeProgress, void>({
      query: () => "platform/policy-notices",
      providesTags: ["PlatformStats"],
    }),
    // Refused or not, the figures are read again: a refusal means that they were out of date.
    sendPolicyNoticeAgain: builder.mutation<PolicyNoticeSentAgain, void>({
      query: () => ({ url: "platform/policy-notices/send-again", method: "POST" }),
      invalidatesTags: ["PlatformStats"],
    }),
    getSupportFigures: builder.query<SupportFigures, SupportFiguresPeriod>({
      query: (days) => `platform/support-figures?days=${days}`,
      providesTags: ["PlatformStats"],
    }),
    getAuditLog: builder.query<AuditLogPageResponse, AuditLogQueryParams | void>({
      query: (params) => ({ url: "platform/audit-log", params: params ?? undefined }),
      providesTags: ["AuditLog"],
    }),
    // The named action and target-type choices for the filters; fixed for a given deploy.
    getAuditLogVocabulary: builder.query<AuditLogVocabularyResponse, void>({
      query: () => "platform/audit-log/vocabulary",
      keepUnusedDataFor: 3600,
    }),
    // PB5: the admin Health page. The page polls it every 60 s (pollingInterval); the server caches it 30 s.
    getPlatformHealth: builder.query<PlatformHealthResponse, void>({
      query: () => "platform/health",
      providesTags: ["PlatformHealth"],
    }),
    getLiveTrafficSnapshot: builder.query<LiveTrafficSnapshotResponse, void>({
      query: () => "platform/traffic/live",
      providesTags: ["LiveTraffic"],
    }),
    getTrafficHistory: builder.query<TrafficHistoryResponse, { days?: number } | void>({
      query: (args) => `platform/traffic/history${args?.days ? `?days=${args.days}` : ""}`,
      providesTags: ["TrafficHistory"],
    }),
    getTrafficBreakdown: builder.query<TrafficBreakdownResponse, { days?: number } | void>({
      query: (args) => `platform/traffic/breakdown${args?.days ? `?days=${args.days}` : ""}`,
      providesTags: ["TrafficBreakdown"],
    }),
    turnOffOwnerTwoStep: builder.mutation<void, { studioId: string; reason: string }>({
      query: ({ studioId, reason }) => ({
        url:    `platform/studios/${studioId}/owner-two-step/turn-off`,
        method: "POST",
        body:   { reason },
      }),
      // Also when it was refused: the page may show an old state.
      invalidatesTags: (_result, _err, { studioId }) => [{ type: "AdminStudioSummary", id: studioId }],
    }),
    startImpersonation: builder.mutation<ImpersonationTokenResponse, { studioId: string; reasonCode: string }>({
      query: ({ studioId, reasonCode }) => ({
        url:    `platform/studios/${studioId}/impersonate`,
        method: "POST",
        body:   { reasonCode },
      }),
      invalidatesTags: ["ImpersonationSession"],
    }),
    endImpersonationSession: builder.mutation<void, string>({
      query: (sessionId) => ({
        url:    `platform/impersonation-sessions/${sessionId}/end`,
        method: "POST",
      }),
      invalidatesTags: ["ImpersonationSession"],
    }),
    getImpersonationSessions: builder.query<ImpersonationSessionPageResponse, { studioId?: string; page?: number; pageSize?: number } | void>({
      query: (params) => ({ url: "platform/impersonation-sessions", params: params ?? undefined }),
      providesTags: ["ImpersonationSession"],
    }),
  }),
});

export const {
  useGetPlatformStatsQuery,
  useGetAdminStudioSummaryQuery,
  useGetMrrHistoryQuery,
  useGetMrrMovementsQuery,
  useGetRevenueRetentionQuery,
  useBackfillBilledAmountsMutation,
  useBackfillRevenueLedgerMutation,
  useMoveFilesToPrivateStorageMutation,
  useGetPlatformSubscriptionsQuery,
  useGetPlatformStudioOptionsQuery,
  useGetAdminStudioListQuery,
  useExtendTrialMutation,
  useGetIndustryReportsQuery,
  useTriggerIndustryReportMutation,
  useGetPlatformReferralCodesQuery,
  useDeactivateReferralCodeMutation,
  useGenerateReferralCodeForStudioMutation,
  useReactivateReferralCodeMutation,
  useDeleteReferralCodeMutation,
  useActivateSubscriptionManuallyMutation,
  useGetStudioBillingDetailsQuery,
  useCancelSubscriptionMutation,
  useGetCancellationQuoteQuery,
  useGetFailedRefundsQuery,
  useGetRefundsQuery,
  useGetLaunchOfferStepUpsQuery,
  useGetInvoicesToIssueQuery,
  useGetInvoicesToIssueCountQuery,
  useRecordFiscalInvoiceMutation,
  useEditFiscalInvoiceMutation,
  useSetFiscalInvoiceNeededMutation,
  useMarkRefundPaidMutation,
  useSetDunningExclusionMutation,
  useResyncPokSubscriptionMutation,
  useGetPlanUsageReportQuery,
  useGetHelpSearchInsightsQuery,
  useGetPolicyNoticeProgressQuery,
  useSendPolicyNoticeAgainMutation,
  useGetSupportFiguresQuery,
  useGetAuditLogQuery,
  useGetAuditLogVocabularyQuery,
  useGetLiveTrafficSnapshotQuery,
  useGetPlatformHealthQuery,
  useGetTrafficHistoryQuery,
  useGetTrafficBreakdownQuery,
  useTurnOffOwnerTwoStepMutation,
  useStartImpersonationMutation,
  useEndImpersonationSessionMutation,
  useGetImpersonationSessionsQuery,
} = platformApi;
