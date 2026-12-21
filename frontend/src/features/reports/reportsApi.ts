import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";
import type { ArtistEarningsResponse, OwnerMonthlySummary, RevenueSummaryResponse } from "./report.types";

export const reportsApi = createApi({
  reducerPath: "reportsApi",
  baseQuery,
  tagTypes: ["RevenueSummary", "MyEarnings", "MonthlySummaries"],
  endpoints: (builder) => ({
    getRevenueSummary: builder.query<RevenueSummaryResponse, void>({
      query: () => "reports/revenue-summary",
      providesTags: ["RevenueSummary"],
    }),
    // OWNER-DASHBOARD: the same summary for one period (the owner home's "Revenue today", the studio's day as UTC).
    getRevenueSummaryForPeriod: builder.query<RevenueSummaryResponse, { from: string; to: string }>({
      query: ({ from, to }) => ({ url: "reports/revenue-summary", params: { from, to } }),
      providesTags: ["RevenueSummary"],
    }),
    getMyEarnings: builder.query<ArtistEarningsResponse, void>({
      query: () => "reports/my-earnings",
      providesTags: ["MyEarnings"],
    }),
    // W6: stored once a month on the 1st, newest first (the last 12).
    getMonthlySummaries: builder.query<OwnerMonthlySummary[], void>({
      query: () => "reports/monthly-summaries",
      providesTags: ["MonthlySummaries"],
    }),
  }),
});

export const {
  useGetRevenueSummaryQuery, useGetRevenueSummaryForPeriodQuery, useGetMyEarningsQuery, useGetMonthlySummariesQuery,
} = reportsApi;
