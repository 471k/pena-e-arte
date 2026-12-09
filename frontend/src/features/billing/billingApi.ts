import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import { studiosApi } from "@/features/studios/studiosApi";
import type { SubscriptionResponse, PlanResponse, OwnerPlanResponse, CreateSubscriptionRequest, BillingPortalResponse, PlanUsageResponse, CancellationQuoteResponse, ConfirmCancellationRequest, PokCheckoutResponse, PokCheckoutStatusResponse, PokCardUpdateResponse, PokRetryPaymentResponse, PokPlanChangeQuoteResponse, PokPlanChangeResponse, ChangePokPlanRequest, PokPlansOverviewResponse, PokProvisionResultResponse } from "./billing.types";

export interface PlanPriceRequest {
  interval:       string;
  price:          number;
  stripePriceId?: string | null;
  isActive?:      boolean;
}

export interface CreatePlanRequest {
  name:                     string;
  yearlyDiscountPercent:    number;
  prices:                   PlanPriceRequest[];
  maxArtists?:              number | null;
  maxAppointmentsPerMonth?: number | null;
  /** Retired in W3: not enforced; the admin editor no longer sends it. */
  maxNotificationsPerMonth?: number | null;
  /** W3: SMS per calendar month; null = unlimited, 0 = none. */
  maxSmsPerMonth?:          number | null;
  /** CMP1: campaign emails per calendar month; null = unlimited, 0 = none. */
  maxCampaignEmailsPerMonth?: number | null;
  maxStorageGb?:            number | null;
  maxLocations?:            number | null;
  allowApiAccess?:          boolean;
  prioritySupport?:         boolean;
  allowBrandingRemoval?:    boolean;
  allowMarketingCampaigns?: boolean;
}

export interface UpdatePlanRequest {
  name:                     string;
  yearlyDiscountPercent:    number;
  prices:                   PlanPriceRequest[];
  allowBrandingRemoval:     boolean;
  maxArtists?:              number | null;
  maxAppointmentsPerMonth?: number | null;
  /** Retired in W3: not enforced; the admin editor no longer sends it. */
  maxNotificationsPerMonth?: number | null;
  /** W3: SMS per calendar month; null = unlimited, 0 = none. */
  maxSmsPerMonth?:          number | null;
  /** CMP1: campaign emails per calendar month; null = unlimited, 0 = none. */
  maxCampaignEmailsPerMonth?: number | null;
  maxStorageGb?:            number | null;
  maxLocations?:            number | null;
  allowApiAccess?:          boolean;
  prioritySupport?:         boolean;
  allowMarketingCampaigns?: boolean;
}

export const billingApi = createApi({
  reducerPath: "billingApi",
  baseQuery,
  tagTypes: ["Subscription", "Plan", "PokPlans"],
  endpoints: (builder) => ({
    // The owner's catalogue: no subscriber counts, no Stripe price ids, no retired plans (W7).
    getPlans: builder.query<OwnerPlanResponse[], void>({
      query: () => "billing/plans",
      providesTags: ["Plan"],
    }),
    getSubscription: builder.query<SubscriptionResponse, void>({
      query: () => "billing/subscription",
      providesTags: ["Subscription"],
    }),
    getPlanUsage: builder.query<PlanUsageResponse | null, void>({
      query: () => "billing/usage",
      providesTags: ["Subscription"],
    }),
    createSubscription: builder.mutation<SubscriptionResponse, CreateSubscriptionRequest>({
      query: (body) => ({ url: "billing/subscription", method: "POST", body }),
      invalidatesTags: ["Subscription"],
    }),
    // Card subscribe via Stripe-hosted Checkout — returns a URL to redirect to.
    createCheckout: builder.mutation<
      { url: string },
      { planId: string; billingInterval: string; successUrl: string; cancelUrl: string }
    >({
      query: (body) => ({ url: "billing/subscription/checkout", method: "POST", body }),
    }),
    // Reconcile after returning from Checkout (in case the webhook was missed).
    finalizeCheckout: builder.mutation<SubscriptionResponse | null, { sessionId: string }>({
      query: (body) => ({ url: "billing/subscription/checkout/finalize", method: "POST", body }),
      invalidatesTags: ["Subscription"],
    }),
    // Plan switching: upgrades apply immediately (prorated), downgrades at period end
    changePlan: builder.mutation<SubscriptionResponse, { planId: string; billingInterval: string }>({
      query: (body) => ({ url: "billing/subscription/plan", method: "PUT", body }),
      invalidatesTags: ["Subscription"],
    }),
    cancelPlanChange: builder.mutation<SubscriptionResponse, void>({
      query: () => ({ url: "billing/subscription/plan/pending", method: "DELETE" }),
      invalidatesTags: ["Subscription"],
    }),
    // Cancellation quote + confirm — replaces Stripe-portal cancellation (A4). The quote is
    // always computed by the same formula that actually issues the refund on confirm, and the
    // confirm sends that quote back: the server refuses (409 CANCELLATION_QUOTE_CHANGED) if it
    // no longer matches (E05b-2, O07).
    getCancellationQuote: builder.query<CancellationQuoteResponse, void>({
      query: () => "billing/subscription/cancel/quote",
    }),
    cancelSubscription: builder.mutation<SubscriptionResponse, ConfirmCancellationRequest>({
      query: (body) => ({ url: "billing/subscription/cancel", method: "POST", body }),
      invalidatesTags: ["Subscription"],
    }),
    keepSubscription: builder.mutation<SubscriptionResponse, void>({
      query: () => ({ url: "billing/subscription/cancel", method: "DELETE" }),
      invalidatesTags: ["Subscription"],
    }),
    // Opens a Stripe Customer Portal session for the owner to manage payment method,
    // download invoices, and cancel. Returns a Stripe-hosted URL to redirect to.
    // W1 S2: POK card checkout. The server returns POK's own page; the client never builds a checkout URL.
    createPokCheckout: builder.mutation<PokCheckoutResponse, { planId: string; billingInterval: "Monthly" | "Yearly" }>({
      query: (body) => ({ url: "billing/subscription/pok-checkout", method: "POST", body }),
    }),
    // The return page asks "did it go through?" every 5 s for up to 60 s (a query, so it can poll; the server
    // checks the id against the studio's own checkout and asks POK). Activation refreshes the subscription.
    finalizePokCheckout: builder.query<PokCheckoutStatusResponse, { subscriptionId: string }>({
      query: (body) => ({ url: "billing/subscription/pok-checkout/finalize", method: "POST", body }),
      async onQueryStarted(_arg, { dispatch, queryFulfilled }) {
        try {
          const { data } = await queryFulfilled;
          if (data.status === "active") {
            dispatch(billingApi.util.invalidateTags(["Subscription"]));
            // The app-wide banner reads the studio (subscriptionStatus), a separate API slice.
            dispatch(studiosApi.util.invalidateTags(["Studio"]));
          }
        } catch {
          // The page shows the error state; nothing to refresh.
        }
      },
    }),
    // W1 S4c: the quote for changing the POK card plan (never cached: the refund moves with the clock), then the change
    // with that quote echoed. An upgrade answers POK's checkout page and changes nothing until it's paid; a downgrade
    // is scheduled on POK at once, so the subscription is re-read.
    getPokPlanChangeQuote: builder.query<PokPlanChangeQuoteResponse, { planId: string; billingInterval: "Monthly" | "Yearly" }>({
      query: ({ planId, billingInterval }) => ({
        url: "billing/subscription/pok-change/quote",
        params: { planId, billingInterval },
      }),
      keepUnusedDataFor: 0,
    }),
    changePokPlan: builder.mutation<PokPlanChangeResponse, ChangePokPlanRequest>({
      query: (body) => ({ url: "billing/subscription/pok-change", method: "POST", body }),
      // S4-auto: a saved-card request can change the plan in the same request, and after an error its outcome is not
      // known here, so the subscription is re-read in both cases. Without it (the server's switch is off): as before.
      invalidatesTags: (result, error, body) =>
        result?.kind === "Downgrade" || result?.savedCard === "charged" || (error !== undefined && body.savedCardCharge === true)
          ? ["Subscription"]
          : [],
      // The plan the studio record carries drives limits and banners elsewhere (another API slice).
      async onQueryStarted(_body, { dispatch, queryFulfilled }) {
        try {
          const { data } = await queryFulfilled;
          if (data.savedCard === "charged") dispatch(studiosApi.util.invalidateTags(["Studio"]));
        } catch {
          // The dialog shows the error.
        }
      },
    }),
    // S4-auto: the owner stops the saved-card charge scheduled for the period end. 409 once it has started.
    stopPokAutomaticCharge: builder.mutation<void, void>({
      query: () => ({ url: "billing/subscription/pok-change/automatic-charge/stop", method: "POST" }),
      invalidatesTags: ["Subscription"],
    }),
    // W1 S3: POK's own page to change the card (the client never builds the URL). No tag: nothing changes until POK
    // confirms, and the Billing page refetches when the owner comes back.
    startPokCardUpdate: builder.mutation<PokCardUpdateResponse, void>({
      query: () => ({ url: "billing/subscription/pok-card", method: "POST" }),
    }),
    // Charges a past-due POK subscription now (uses one of POK's scheduled tries). A paid retry makes the studio
    // Active in the same request, so the subscription is re-read either way.
    retryPokPayment: builder.mutation<PokRetryPaymentResponse, void>({
      query: () => ({ url: "billing/subscription/pok-retry", method: "POST" }),
      invalidatesTags: ["Subscription"],
      // The past-due banner at the top reads the studio record (another API slice): refresh it too, or it stays up
      // after a paid retry until the page is reloaded (seen in the 4 Dec staging run).
      async onQueryStarted(_arg, { dispatch, queryFulfilled }) {
        try {
          await queryFulfilled;
          dispatch(studiosApi.util.invalidateTags(["Studio"]));
        } catch {
          // The Billing page shows the error; nothing changed.
        }
      },
    }),
    createPortalSession: builder.mutation<BillingPortalResponse, { returnUrl: string }>({
      query: (body) => ({ url: "billing/portal", method: "POST", body }),
    }),
    // Admin plan management: the full catalogue, retired plans included, with counts and Stripe ids.
    getAdminPlans: builder.query<PlanResponse[], void>({
      query: () => "platform/plans",
      providesTags: ["Plan"],
    }),
    // W1 S2 (admin): the active POK merchant's 15 plans, and the run that creates the missing ones.
    getPokPlans: builder.query<PokPlansOverviewResponse, void>({
      query: () => "platform/pok/plans",
      providesTags: ["PokPlans"],
    }),
    provisionPokPlans: builder.mutation<PokProvisionResultResponse, void>({
      query: () => ({ url: "platform/pok/plans/provision", method: "POST" }),
      invalidatesTags: ["PokPlans"],
    }),
    createPlan: builder.mutation<PlanResponse, CreatePlanRequest>({
      query: (body) => ({ url: "billing/plans", method: "POST", body }),
      invalidatesTags: ["Plan"],
    }),
    updatePlan: builder.mutation<PlanResponse, { id: string } & UpdatePlanRequest>({
      query: ({ id, ...body }) => ({ url: `billing/plans/${id}`, method: "PUT", body }),
      invalidatesTags: ["Plan"],
    }),
    deletePlan: builder.mutation<void, string>({
      query: (id) => ({ url: `billing/plans/${id}`, method: "DELETE" }),
      invalidatesTags: ["Plan"],
    }),
  }),
});

export const {
  useGetPlansQuery,
  useGetSubscriptionQuery,
  useGetPlanUsageQuery,
  useCreateSubscriptionMutation,
  useCreateCheckoutMutation,
  useFinalizeCheckoutMutation,
  useChangePlanMutation,
  useCancelPlanChangeMutation,
  useGetCancellationQuoteQuery,
  useCancelSubscriptionMutation,
  useKeepSubscriptionMutation,
  useCreatePortalSessionMutation,
  useCreatePokCheckoutMutation,
  useStartPokCardUpdateMutation,
  useRetryPokPaymentMutation,
  useGetPokPlanChangeQuoteQuery,
  useChangePokPlanMutation,
  useStopPokAutomaticChargeMutation,
  useFinalizePokCheckoutQuery,
  useGetPokPlansQuery,
  useProvisionPokPlansMutation,
  useGetAdminPlansQuery,
  useCreatePlanMutation,
  useUpdatePlanMutation,
  useDeletePlanMutation,
} = billingApi;
