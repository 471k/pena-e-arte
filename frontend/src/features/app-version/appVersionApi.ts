import { createApi, fetchBaseQuery } from "@reduxjs/toolkit/query/react";
import { parseLiveVersion } from "./commitSha";

export interface LiveVersion {
  /** The commit the server's `/version.json` names, or `null` when the answer was not a version file. */
  commit: string | null;
  /** The build id it names (REL2), or `null` when it names none (a file from before REL2) or is not a version file. */
  build: string | null;
}

/** How often an open tab asks which version is live. The window regaining focus and the network coming back
 *  ask as well (`refetchOnFocus` / `refetchOnReconnect` where the query is used). */
export const VERSION_POLL_MS = 5 * 60 * 1000;

// Its own base query, on purpose, and NOT shared/api/baseQuery:
//  - `/version.json` is a static file on the app's own origin (written at build time by
//    scripts/app-version-plugin.ts, served `no-store` by nginx). It is not under /api/v1.
//  - It sends no Authorization and no X-Tenant-Id header: the file is public and the same for everyone.
//  - A failure here (offline, 404 on an image built without a commit id, a proxy error) must never reach the
//    session logic in baseQuery (401 -> renew or sign out) or raise a banner. It is simply "unknown".
export const appVersionApi = createApi({
  reducerPath: "appVersionApi",
  baseQuery: fetchBaseQuery({ baseUrl: "/" }),
  endpoints: (builder) => ({
    getLiveVersion: builder.query<LiveVersion, void>({
      // `cache: "no-store"` keeps the browser's HTTP cache out of it whatever a proxy does to the headers.
      // Read as text and parsed by hand: an HTML answer (the app shell from a dev server or a misrouted
      // proxy) then becomes `commit: null` instead of a parsing error or, worse, a "different" version.
      query: () => ({ url: "version.json", cache: "no-store", responseHandler: "text" }),
      transformResponse: (body: string): LiveVersion => parseLiveVersion(body),
    }),
  }),
});

export const { useGetLiveVersionQuery } = appVersionApi;
