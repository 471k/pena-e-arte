import { createApi } from "@reduxjs/toolkit/query/react";
import { baseQuery } from "@/shared/api/baseQuery";

/** A client the quick search found. Contact details arrive already shortened: the server never sends the rest. */
export interface QuickSearchClient {
  id: string;
  name: string;
  phoneLast4: string | null;
  maskedEmail: string;
}

export interface QuickSearchAppointment {
  id: string;
  clientName: string;
  /** UTC instant; shown in the studio's zone. */
  date: string;
  serviceName: string | null;
}

export interface QuickSearchResponse {
  clients: QuickSearchClient[];
  appointments: QuickSearchAppointment[];
}

/** PB4: GET /api/v1/search?q=, the studio's clients and upcoming appointments for the staff quick search. */
export const searchApi = createApi({
  reducerPath: "searchApi",
  baseQuery,
  endpoints: (builder) => ({
    quickSearch: builder.query<QuickSearchResponse, string>({
      query: (q) => ({ url: "search", params: { q } }),
      // Results are about people and bookings that change: keep nothing once the search box has moved on.
      keepUnusedDataFor: 0,
    }),
  }),
});

export const { useQuickSearchQuery } = searchApi;
