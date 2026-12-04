import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import type {
  PaymentResponse,
  PaymentConfirmationResponse,
  PaymentIntentResponse,
  ClientTokenResponse,
  CreatePaymentIntentRequest,
  UpdateSessionSplitsRequest,
  GetPaymentsParams,
  PaymentCapabilitiesResponse,
  ConnectPokAccountRequest,
  PokConnectionStatusResponse,
  DisconnectPokAccountRequest,
  PayWithSavedCardRequest,
  PayWithSavedCardSetupResponse,
  UnsettledPaymentsResponse,
} from "./payment.types";

export const paymentsApi = createApi({
  reducerPath: "paymentsApi",
  baseQuery,
  tagTypes: ["Payment"],
  endpoints: (builder) => ({
    getPayments: builder.query<PaymentResponse[], GetPaymentsParams>({
      query: ({ lastSeenId, pageSize = 20, search, status, from, to } = {}) => ({
        url:    "payments",
        params: {
          ...(lastSeenId ? { lastSeenId } : {}),
          pageSize,
          ...(search ? { search } : {}),
          ...(status ? { status } : {}),
          ...(from ? { from } : {}),
          ...(to ? { to } : {}),
        },
      }),
      providesTags: ["Payment"],
    }),
    // Owner: card payments the reconciliation job hasn't settled (E05b-2, O06). Read-only.
    getUnsettledPayments: builder.query<UnsettledPaymentsResponse, void>({
      query: () => "payments/unsettled",
      providesTags: ["Payment"],
    }),
    getPaymentByAppointment: builder.query<PaymentResponse, string>({
      query: (appointmentId) => `payments/appointment/${appointmentId}`,
      providesTags: (_result, _error, appointmentId) => [
        { type: "Payment" as const, id: `appt:${appointmentId}` },
      ],
    }),
    createPaymentIntent: builder.mutation<PaymentIntentResponse, CreatePaymentIntentRequest>({
      query: (body) => ({ url: "payments", method: "POST", body }),
      invalidatesTags: ["Payment"],
    }),
    declareCashDeposit: builder.mutation<PaymentResponse, { appointmentId: string; note?: string }>({
      query: (body) => ({ url: "payments/cash", method: "POST", body }),
      invalidatesTags: ["Payment"],
    }),
    // Client-facing: create (or resume) the card deposit intent for own appointment
    createDepositPayment: builder.mutation<PaymentIntentResponse, { appointmentId: string }>({
      query: (body) => ({ url: "payments/deposit", method: "POST", body }),
      invalidatesTags: ["Payment"],
    }),
    // Sets up a 3DS challenge for a saved card against a fresh (or resumed) deposit hold —
    // the caller still re-calls createDepositPayment after payByCardToken succeeds, same
    // "never trust the client-side callback" discipline as a new-card checkout.
    payWithSavedCard: builder.mutation<PayWithSavedCardSetupResponse, PayWithSavedCardRequest>({
      query: (body) => ({ url: "payments/deposit/pay-with-saved-card", method: "POST", body }),
    }),
    confirmCashDeposit: builder.mutation<PaymentResponse, string>({
      query: (id) => ({ url: `payments/${id}/cash/confirm`, method: "POST" }),
      // Confirming cash also flips Appointment.DepositStatus server-side, but
      // Appointment lives in a separate RTK Query slice — invalidatesTags here
      // can't reach it, so we invalidate appointmentsApi's cache explicitly.
      async onQueryStarted(_id, { dispatch, queryFulfilled }) {
        try {
          await queryFulfilled;
          dispatch(appointmentsApi.util.invalidateTags(["Appointment"]));
        } catch {
          // Mutation failed — nothing to invalidate.
        }
      },
      invalidatesTags: ["Payment"],
    }),
    captureDeposit: builder.mutation<PaymentResponse, string>({
      query: (id) => ({ url: `payments/${id}/capture`, method: "POST" }),
      invalidatesTags: ["Payment"],
    }),
    refundPayment: builder.mutation<PaymentResponse, { id: string; amount?: number }>({
      query: ({ id, amount }) => ({
        url:    `payments/${id}/refund`,
        method: "POST",
        params: amount !== undefined ? { amount } : {},
      }),
      invalidatesTags: ["Payment"],
    }),
    updateSessionSplits: builder.mutation<PaymentResponse, { id: string; body: UpdateSessionSplitsRequest }>({
      query: ({ id, body }) => ({ url: `payments/${id}/splits`, method: "PUT", body }),
      invalidatesTags: ["Payment"],
    }),
    getPaymentClientToken: builder.query<ClientTokenResponse, string>({
      query: (id) => `payments/${id}/client-token`,
    }),
    // Called right after the POK widget's own onSuccess fires — that callback is UX only, never
    // a source of truth (ADR-0001). Re-fetches the real status from POK before reporting success.
    confirmCardPayment: builder.mutation<PaymentConfirmationResponse, string>({
      query: (id) => ({ url: `payments/${id}/confirm`, method: "POST" }),
      invalidatesTags: ["Payment"],
    }),
    // The same POST, as a query, for /payment-result (C08): the page reads the server on arrival and on
    // "Refresh", and says nothing about money until this answers. A query rather than the mutation so the
    // read starts from the hook (no effect-driven fetch) and refetch() re-asks POK. The POST is safe to
    // repeat: it only ever moves a payment toward what POK reports, and returns early once resolved.
    // Never cached between visits: a stale answer on a money page is the defect this replaces.
    getPaymentResult: builder.query<PaymentConfirmationResponse, string>({
      query: (id) => ({ url: `payments/${id}/confirm`, method: "POST" }),
      keepUnusedDataFor: 0,
    }),
    getPaymentCapabilities: builder.query<PaymentCapabilitiesResponse, void>({
      query: () => "payments/capabilities",
      // Tagged so connectPokAccount's invalidatesTags: ["Payment"] refreshes this too — otherwise
      // an owner who already loaded a page caching cardPaymentsAvailable:false keeps seeing that
      // after connecting POK, until a full page reload.
      providesTags: ["Payment"],
    }),
    connectPokAccount: builder.mutation<void, ConnectPokAccountRequest>({
      query: (body) => ({ url: "payments/pok/connect", method: "POST", body }),
      invalidatesTags: ["Payment"],
    }),
    getPokConnectionStatus: builder.query<PokConnectionStatusResponse, void>({
      query: () => "payments/pok/connection",
      providesTags: ["Payment"],
    }),
    // A query value, not a body: a DELETE body isn't reliably sent or bound.
    disconnectPokAccount: builder.mutation<void, DisconnectPokAccountRequest>({
      query: ({ confirmRefundableCount }) => ({
        url:    "payments/pok/connection",
        method: "DELETE",
        params: confirmRefundableCount === undefined ? undefined : { confirmRefundableCount },
      }),
      // Only a real disconnect changes what the card shows; a 409 carries its own numbers for the dialog.
      invalidatesTags: (_result, error) => (error ? [] : ["Payment"]),
    }),
    downloadInvoice: builder.mutation<Blob, string>({
      query: (id) => ({
        url:             `payments/${id}/invoice`,
        method:          "GET",
        responseHandler: (response) => response.blob(),
      }),
    }),
  }),
});

export const {
  useGetPaymentsQuery,
  useGetUnsettledPaymentsQuery,
  useGetPaymentByAppointmentQuery,
  useCreatePaymentIntentMutation,
  useDeclareCashDepositMutation,
  useCreateDepositPaymentMutation,
  usePayWithSavedCardMutation,
  useConfirmCashDepositMutation,
  useCaptureDepositMutation,
  useRefundPaymentMutation,
  useUpdateSessionSplitsMutation,
  useGetPaymentClientTokenQuery,
  useConfirmCardPaymentMutation,
  useGetPaymentResultQuery,
  useDownloadInvoiceMutation,
  useGetPaymentCapabilitiesQuery,
  useConnectPokAccountMutation,
  useGetPokConnectionStatusQuery,
  useDisconnectPokAccountMutation,
} = paymentsApi;
