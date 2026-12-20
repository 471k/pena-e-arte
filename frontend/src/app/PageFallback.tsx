import type { ReactElement } from "react";
import { Loader2 } from "lucide-react";
import { useElapsed } from "./useElapsed";

const SHOW_AFTER_MS = 300;

/**
 * In place of a page whose code is still on its way, when there is no earlier page to keep showing: the first load of a
 * deep link, or a redirect from one. Only the page's own background at first, so a quick load doesn't flash.
 */
export function PageFallback(): ReactElement {
  const slow: boolean = useElapsed(SHOW_AFTER_MS);
  return (
    <div role="status" data-testid="page-fallback" className="flex min-h-screen items-center justify-center bg-background p-8 text-sm text-muted-foreground">
      {slow && (
        <span className="flex items-center gap-2">
          <Loader2 className="h-5 w-5 motion-safe:animate-spin" aria-hidden="true" />
          Loading…
        </span>
      )}
    </div>
  );
}
