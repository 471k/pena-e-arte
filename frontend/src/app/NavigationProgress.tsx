import type { ReactElement } from "react";
import { createPortal } from "react-dom";
import { useNavigation } from "react-router-dom";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useElapsed } from "./useElapsed";

const SHOW_AFTER_MS = 150;
const LOADING_PAGE = "Loading page…";

function ProgressBar(): ReactElement {
  const slow: boolean = useElapsed(SHOW_AFTER_MS);
  // In <body>, not here: the root route is outside every [data-theme] scope, and only body's other children take the
  // open page's palette (index.css). The region is there before its text, so the text is read out.
  return createPortal(
    <>
      {slow && (
        <div
          aria-hidden="true"
          data-testid="navigation-progress"
          className="pointer-events-none fixed inset-x-0 top-0 z-[1300] h-[3px] bg-primary motion-safe:animate-pulse"
        />
      )}
      <LiveAnnouncement message={slow ? LOADING_PAGE : ""} />
    </>,
    document.body,
  );
}

/** Says that the next page is loading while the open one stays on the screen. Nothing for a page that comes at once. */
export function NavigationProgress(): ReactElement | null {
  return useNavigation().state === "loading" ? <ProgressBar /> : null;
}
