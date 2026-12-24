import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type {
  FeedbackReportFilters,
  FeedbackReportResponse,
  MyFeedbackReportResponse,
  SubmitFeedbackRequest,
  UpdateFeedbackStatusRequest,
  FeedbackMessageResponse,
  PlatformAdmin,
  PostFeedbackMessageRequest,
  SendSupportRequest,
  StudioSupportRequestFilters,
  StudioSupportRequestPage,
  SupportChatFigures,
  SupportChatText,
  SupportRequestSent,
} from "./feedback.types";

export const feedbackApi = createApi({
  reducerPath: "feedbackApi",
  baseQuery,
  tagTypes: ["Feedback", "FeedbackMessage", "NewAnswers"],
  endpoints: (builder) => ({
    submitFeedback: builder.mutation<MyFeedbackReportResponse, SubmitFeedbackRequest>({
      query: (body) => ({ url: "feedback", method: "POST", body }),
      invalidatesTags: ["Feedback"],
    }),
    sendSupportRequest: builder.mutation<SupportRequestSent, SendSupportRequest>({
      query: (body) => ({ url: "support/requests", method: "POST", body }),
      invalidatesTags: ["Feedback"],
    }),
    /** On how many of my support requests there is an answer I haven't opened. */
    getNewSupportAnswers: builder.query<{ count: number }, void>({
      query: () => "support/requests/new-answers",
      providesTags: ["NewAnswers"],
    }),
    markSupportRequestRead: builder.mutation<void, string>({
      query: (id) => ({ url: `support/requests/${id}/read`, method: "POST" }),
      invalidatesTags: ["NewAnswers", "Feedback"],
    }),
    /** The requests sent to the owner's studio. */
    getStudioSupportRequests: builder.query<StudioSupportRequestPage, StudioSupportRequestFilters>({
      query: (params) => ({ url: "support/studio-requests", params }),
      providesTags: ["Feedback"],
    }),
    updateStudioSupportRequestStatus: builder.mutation<void, { id: string; status: "Reviewing" | "Resolved" }>({
      query: ({ id, status }) => ({ url: `support/studio-requests/${id}/status`, method: "PATCH", body: { status } }),
      invalidatesTags: ["Feedback"],
    }),
    getFeedbackReports: builder.query<FeedbackReportResponse[], FeedbackReportFilters | void>({
      query: (params) => ({ url: "platform/feedback", params: params ?? undefined }),
      providesTags: ["Feedback"],
    }),
    getPlatformAdmins: builder.query<PlatformAdmin[], void>({
      query: () => "platform/feedback/assignees",
    }),
    assignFeedback: builder.mutation<void, { id: string; userId: string | null }>({
      query: ({ id, userId }) => ({ url: `platform/feedback/${id}/assignee`, method: "PATCH", body: { userId } }),
      invalidatesTags: ["Feedback"],
    }),
    getSupportChatFigures: builder.query<SupportChatFigures, string>({
      query: (id) => `platform/feedback/${id}/chat`,
    }),
    /** Reading leaves a trace, so it is a mutation: never repeated on its own, and gone when it leaves the screen. */
    readSupportChat: builder.mutation<SupportChatText, { id: string; reason: string }>({
      query: ({ id, reason }) => ({ url: `platform/feedback/${id}/chat/read`, method: "POST", body: { reason } }),
      invalidatesTags: ["Feedback"],
    }),
    updateFeedbackStatus: builder.mutation<
      FeedbackReportResponse,
      { id: string } & UpdateFeedbackStatusRequest
    >({
      query: ({ id, ...body }) => ({
        url:    `platform/feedback/${id}/status`,
        method: "PATCH",
        body,
      }),
      invalidatesTags: ["Feedback"],
    }),
    getMyFeedbackReports: builder.query<MyFeedbackReportResponse[], { type?: string } | void>({
      query: (args) => `feedback/mine${args?.type ? `?type=${args.type}` : ""}`,
      providesTags: ["Feedback"],
    }),
    getFeedbackMessages: builder.query<FeedbackMessageResponse[], string>({
      query: (feedbackReportId) => `feedback/${feedbackReportId}/messages`,
      providesTags: (_result, _err, id) => [{ type: "FeedbackMessage", id }],
    }),
    postFeedbackMessage: builder.mutation<
      FeedbackMessageResponse,
      { feedbackReportId: string; mayReopen?: boolean } & PostFeedbackMessageRequest
    >({
      query: ({ feedbackReportId, body }) => ({
        url:    `feedback/${feedbackReportId}/messages`,
        method: "POST",
        body: { body },
      }),
      // "Feedback" backs the report-list queries (admin inbox, client's own tickets) —
      // only worth invalidating when this reply could actually change a report-level field.
      // Mirrors PostFeedbackMessageHandler's own reopen condition: the requester's reply in a
      // closed request opens it again; anyone else's (an admin's, the studio owner's) leaves
      // the report row unchanged, so refetching the whole list would be wasted work.
      invalidatesTags: (_result, _err, { feedbackReportId, mayReopen }) => [
        { type: "FeedbackMessage", id: feedbackReportId },
        ...(mayReopen ? (["Feedback"] as const) : []),
      ],
    }),
  }),
});

export const {
  useSubmitFeedbackMutation,
  useSendSupportRequestMutation,
  useGetNewSupportAnswersQuery,
  useMarkSupportRequestReadMutation,
  useGetStudioSupportRequestsQuery,
  useUpdateStudioSupportRequestStatusMutation,
  useGetFeedbackReportsQuery,
  useGetPlatformAdminsQuery,
  useAssignFeedbackMutation,
  useGetSupportChatFiguresQuery,
  useReadSupportChatMutation,
  useUpdateFeedbackStatusMutation,
  useGetMyFeedbackReportsQuery,
  useGetFeedbackMessagesQuery,
  usePostFeedbackMessageMutation,
} = feedbackApi;
