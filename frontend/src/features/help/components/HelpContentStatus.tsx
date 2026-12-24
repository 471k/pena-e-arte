import type { ReactElement } from "react";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { SUPPORT_REPLIES } from "../supportReplies.generated";

/** While the Help text loads (HELP-TEXT-ON-DEMAND): visible words, announced politely. */
export function HelpLoading(): ReactElement {
  return (
    <p role="status" className="flex items-center justify-center gap-2 py-8 text-sm text-muted-foreground">
      <Loader2 className="h-4 w-4 animate-spin motion-reduce:animate-none" aria-hidden="true" />
      Loading help…
    </p>
  );
}

/**
 * The Help text couldn't be fetched. As for a page (RouteError, PAGES-ON-DEMAND): the usual cause is a release that
 * replaced the files this tab expects, and the browser keeps a failed module failed, so the cure is a reload.
 */
export function HelpLoadError(): ReactElement {
  const offline: boolean = !navigator.onLine;
  return (
    <div className="flex flex-col items-center gap-3 py-8 text-center">
      <div role="alert" className="space-y-1">
        <p className="text-sm font-medium">{offline ? SUPPORT_REPLIES.offline : "A new version of TattooOS is out."}</p>
        <p className="text-sm text-muted-foreground">
          {offline
            ? "Connect to the internet, then reload to open Help."
            : "Reload to open Help. If it still doesn't open, check your connection and try again."}
        </p>
      </div>
      <Button type="button" size="sm" className="min-h-11" onClick={() => window.location.reload()}>Reload</Button>
    </div>
  );
}
