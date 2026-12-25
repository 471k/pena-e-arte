import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";

/** What the signed-in person still has to be told: a legal text changes on `effectiveDate` ("2027-01-05"). */
export interface PolicyNotice {
  key:           string;
  effectiveDate: string;
  message:       string;
}

export const policyNoticeApi = createApi({
  reducerPath: "policyNoticeApi",
  baseQuery,
  endpoints: (builder) => ({
    // Null (204): there is none, or this person closed it on one of their devices.
    getPolicyNotice: builder.query<PolicyNotice | null, void>({
      query: () => "policy-notice",
    }),
    dismissPolicyNotice: builder.mutation<void, { key: string }>({
      query: (body) => ({ url: "policy-notice/dismiss", method: "POST", body }),
      // The notice goes at once, and comes back when the server didn't keep it.
      async onQueryStarted(_arg, { dispatch, queryFulfilled }): Promise<void> {
        const patch = dispatch(policyNoticeApi.util.updateQueryData("getPolicyNotice", undefined, () => null));
        await queryFulfilled.catch(() => { patch.undo(); });
      },
    }),
  }),
});

export const { useGetPolicyNoticeQuery, useDismissPolicyNoticeMutation } = policyNoticeApi;
