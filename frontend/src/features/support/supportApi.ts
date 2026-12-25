import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type { SupportRequestSent } from "@/features/feedback/feedback.types";
import type { SupportAnswer, SupportChatStart, SupportConfig, SupportPictureUpload } from "./support.types";

/** Who is asking: a visitor has addresses of their own, and a session token from the start of their first chat. */
interface Asker {
  guest: boolean;
  sessionToken?: string | null;
}

const base = ({ guest }: Asker): string => (guest ? "support/guest" : "support");
/** In a header, never in the address, where a log would keep it. */
const headers = ({ sessionToken }: Asker): Record<string, string> => (sessionToken ? { "X-Support-Session": sessionToken } : {});

export const supportApi = createApi({
  reducerPath: "supportApi",
  baseQuery,
  tagTypes: ["SupportConfig"],
  endpoints: (builder) => ({
    getSupportConfig: builder.query<SupportConfig, { guest: boolean }>({
      query: (asker) => `${base(asker)}/config`,
      providesTags: ["SupportConfig"],
      // Opening the window again within ten minutes shows it at once.
      keepUnusedDataFor: 600,
    }),
    startSupportChat: builder.mutation<SupportChatStart, Asker>({
      query: (asker) => ({ url: `${base(asker)}/conversations`, method: "POST", headers: headers(asker) }),
    }),
    sendSupportMessage: builder.mutation<SupportAnswer, Asker & { chatId: string; text: string; route: string | null; screenshotId?: string }>({
      query: ({ chatId, text, route, screenshotId, ...asker }) => ({
        url: `${base(asker)}/conversations/${chatId}/messages`, method: "POST", headers: headers(asker), body: { text, route, screenshotId },
      }),
    }),
    presignSupportPicture: builder.mutation<SupportPictureUpload, Asker & { contentType: string; sizeBytes: number }>({
      query: ({ contentType, sizeBytes, ...asker }) => ({
        url: `${base(asker)}/screenshots/presign`, method: "POST", headers: headers(asker), body: { contentType, sizeBytes },
      }),
    }),
    sendGuestSupportRequest: builder.mutation<SupportRequestSent, { sessionToken: string | null; text: string; email: string; consent: boolean; conversationId: string | null; screenshotIds?: string[] }>({
      query: ({ sessionToken, ...body }) => ({
        url: "support/guest/requests", method: "POST", headers: headers({ guest: true, sessionToken }), body,
      }),
    }),
    rateSupportAnswer: builder.mutation<void, Asker & { messageId: string; helpful: boolean }>({
      query: ({ messageId, helpful, ...asker }) => ({
        url: `${base(asker)}/messages/${messageId}/feedback`, method: "POST", headers: headers(asker), body: { helpful },
      }),
    }),
  }),
});

export const { useGetSupportConfigQuery, useRateSupportAnswerMutation, useSendGuestSupportRequestMutation } = supportApi;
