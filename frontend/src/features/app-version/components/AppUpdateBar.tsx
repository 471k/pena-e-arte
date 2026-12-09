import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useGetLiveVersionQuery, VERSION_POLL_MS } from "../appVersionApi";
import { selectUpdateAvailable } from "../appVersionSlice";
import { buildCommit } from "../buildCommit";

export const UPDATE_MESSAGE = "TattooOS has been updated. Reload to get the latest version.";

/**
 * Tells an open tab that a newer version of the app is live (REL1, 8 Dec 2026), and offers to reload.
 *
 * - **It never reloads by itself**: not on a timer, not on a route change, not when the check finds a new
 *   version. A form may hold unsaved work. The only reload is the person pressing the button.
 * - The check is an RTK Query poll of `/version.json` (every 5 minutes, when the window regains focus, when the
 *   network comes back; paused while the tab is hidden). It is skipped when this bundle has no commit id baked
 *   in (local dev, tests), and a failed or unreadable answer shows nothing.
 * - The same bar shows when an API answer asks for a reload (see reloadRequired.ts).
 *
 * Mounted once in main.tsx, above the router, so every signed-in layout and every public page has it. It sits
 * in the page flow at the very top, like the layouts' own system banners (read-only, plan limit, suspension):
 * it pushes the page down by its own height and covers nothing, and every page opens at its top
 * (ScrollRestoration), so the next page a person opens shows it. It is not pinned: pinned at the top it would
 * lie over the pinned shell header (the header's `top-0` cannot be offset from here), and pinned at the bottom
 * it would lie over the quick-book bar and the cookie notice.
 *
 * The sentence is a polite live region that is mounted from the start and filled when the update is found, so
 * a screen reader hears it once. The button is outside the region so its label is not read as part of it.
 * In a bundle with no commit id (local dev, e2e, docker compose) there is no check, so the empty region is not
 * mounted either: it would only add a second `role="status"` to every page; there the region comes with the bar.
 * No dismiss button: the bar is one line, and it goes with the reload.
 */
export function AppUpdateBar() {
  const checking = buildCommit() !== "";
  useGetLiveVersionQuery(undefined, {
    skip: !checking,
    pollingInterval: VERSION_POLL_MS,
    skipPollingIfUnfocused: true,
    refetchOnFocus: true,
    refetchOnReconnect: true,
  });
  const updateAvailable = useAppSelector(selectUpdateAvailable);

  return (
    <div
      data-app-update-bar={updateAvailable ? "shown" : "idle"}
      className={
        updateAvailable
          ? "flex flex-wrap items-center justify-center gap-x-4 gap-y-2 border-b bg-secondary px-4 py-2 text-center text-sm text-secondary-foreground"
          : undefined
      }
    >
      {(checking || updateAvailable) && (
        <LiveAnnouncement className={updateAvailable ? "min-w-0" : undefined}>
          {updateAvailable ? UPDATE_MESSAGE : null}
        </LiveAnnouncement>
      )}
      {updateAvailable && (
        <Button type="button" size="sm" onClick={() => window.location.reload()}>
          Reload
        </Button>
      )}
    </div>
  );
}
