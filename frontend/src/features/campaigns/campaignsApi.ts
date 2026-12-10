import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type { CampaignEmailUsageResponse, CampaignResponse, CreateCampaignRequest } from "./campaigns.types";

export const campaignsApi = createApi({
  reducerPath: "campaignsApi",
  baseQuery,
  tagTypes: ["Campaign", "CampaignUsage"],
  endpoints: (builder) => ({
    getCampaigns: builder.query<CampaignResponse[], void>({
      query: () => "campaigns",
      providesTags: ["Campaign"],
    }),
    // CMP1: "N of M campaign emails used this month". Refetched after every send, refused ones included.
    getCampaignEmailUsage: builder.query<CampaignEmailUsageResponse, void>({
      query: () => "campaigns/usage",
      providesTags: ["CampaignUsage"],
    }),
    createCampaign: builder.mutation<CampaignResponse, CreateCampaignRequest>({
      query: (body) => ({ url: "campaigns", method: "POST", body }),
      invalidatesTags: ["Campaign"],
    }),
    // CMP3: a new draft with the same subject, message and audience (how a sent campaign goes out again).
    duplicateCampaign: builder.mutation<CampaignResponse, string>({
      query: (id) => ({ url: `campaigns/${id}/duplicate`, method: "POST" }),
      invalidatesTags: ["Campaign"],
    }),
    sendCampaign: builder.mutation<CampaignResponse, string>({
      query: (id) => ({ url: `campaigns/${id}/send`, method: "POST" }),
      invalidatesTags: ["Campaign", "CampaignUsage"],
    }),
  }),
});

export const {
  useGetCampaignsQuery,
  useGetCampaignEmailUsageQuery,
  useCreateCampaignMutation,
  useDuplicateCampaignMutation,
  useSendCampaignMutation,
} = campaignsApi;
