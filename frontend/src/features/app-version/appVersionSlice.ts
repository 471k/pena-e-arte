import { createSlice } from "@reduxjs/toolkit";
import { appVersionApi } from "./appVersionApi";
import { buildCommit } from "./buildCommit";
import { isDifferentBuildLive } from "./commitSha";

export interface AppVersionState {
  /**
   * The commit the server last named in `/version.json`. Only a real answer is kept: a failed check (offline,
   * a server error) or an answer that is not a version file leaves the last known value alone, so the bar
   * neither appears nor goes away because of a bad answer.
   */
  liveCommit: string | null;
  /** An API answer said this tab's app is too old to be served (CLIENT_RELOAD_REQUIRED). Only a reload
   *  clears it, so it is never set back to false. */
  reloadRequiredByApi: boolean;
}

const initialState: AppVersionState = { liveCommit: null, reloadRequiredByApi: false };

const appVersionSlice = createSlice({
  name: "appVersion",
  initialState,
  reducers: {
    reloadRequiredByApi: (state) => {
      state.reloadRequiredByApi = true;
    },
  },
  extraReducers: (builder) => {
    builder.addMatcher(appVersionApi.endpoints.getLiveVersion.matchFulfilled, (state, { payload }) => {
      if (payload.commit !== null) state.liveCommit = payload.commit;
    });
  },
});

export const { reloadRequiredByApi } = appVersionSlice.actions;
export default appVersionSlice.reducer;

/**
 * Whether to show the "TattooOS has been updated" bar: the server names another commit than the one this tab's
 * bundle was built from, or an API answer asked for a reload.
 *
 * Derived from the latest known live commit rather than latched on the first difference: during a rollout two
 * versions answer for a minute, and a check that happened to reach a pod of the old version must not leave a
 * tab that is already current asking for a reload for the rest of its life. Once the rollout is over every
 * check says the same, so on a tab that really is old the bar stays until the page is reloaded.
 */
export function selectUpdateAvailable(state: { appVersion: AppVersionState }): boolean {
  const { liveCommit, reloadRequiredByApi: byApi } = state.appVersion;
  return byApi || isDifferentBuildLive(buildCommit(), liveCommit);
}
