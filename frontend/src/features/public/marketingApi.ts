import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";

/** OPT2: what the public email-preferences page shows. An expired link has the studio's name and no switches. */
export type EmailPreferencesLinkStatus = "Active" | "Expired";

export interface EmailPreferencesByLink {
  status:                  EmailPreferencesLinkStatus;
  studioName:              string;
  automaticReminderEmails: boolean | null;
  studioReminderEmails:    boolean | null;
  campaignEmails:          boolean | null;
}

export interface UpdateEmailPreferencesByLinkRequest {
  token:                   string;
  automaticReminderEmails: boolean;
  studioReminderEmails:    boolean;
  campaignEmails:          boolean;
}

export const marketingApi = createApi({
  reducerPath: "marketingApi",
  baseQuery,
  tagTypes: ["EmailPreferencesByLink"],
  endpoints: (builder) => ({
    // POST under the hood, modeled as a query so UnsubscribePage can fetch on mount via
    // the auto-fetching query hook instead of a useEffect-triggered mutation call.
    withdrawMarketingOptIn: builder.query<null, string>({
      query: (token) => ({ url: `marketing/unsubscribe?token=${encodeURIComponent(token)}`, method: "POST" }),
    }),
    // OPT2: the page's read. POST so the token travels in the body: it reaches the page in the URL fragment,
    // which browsers never send to a server. Side-effect free on the server.
    getEmailPreferencesByLink: builder.query<EmailPreferencesByLink, string>({
      query: (token) => ({ url: "public/email-preferences/read", method: "POST", body: { token } }),
      providesTags: ["EmailPreferencesByLink"],
    }),
    updateEmailPreferencesByLink: builder.mutation<void, UpdateEmailPreferencesByLinkRequest>({
      query: (body) => ({ url: "public/email-preferences", method: "PUT", body }),
      invalidatesTags: ["EmailPreferencesByLink"],
    }),
  }),
});

export const {
  useWithdrawMarketingOptInQuery,
  useGetEmailPreferencesByLinkQuery,
  useUpdateEmailPreferencesByLinkMutation,
} = marketingApi;
