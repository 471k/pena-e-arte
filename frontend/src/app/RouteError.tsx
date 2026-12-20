import type { ReactElement } from "react";
import { useRouteError } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { PageLoadError } from "./lazyPage";

/**
 * The root route's error screen: a page whose code could not be fetched, also after the one automatic reload
 * (chunkReload.ts). The usual cause is a release that replaced the files this tab expects.
 */
export function RouteError(): ReactElement {
  const error: unknown = useRouteError();
  // Anything else is a real fault and gets the app's usual error screen (the ErrorBoundary in main.tsx).
  if (!(error instanceof PageLoadError)) throw error;
  const offline: boolean = !navigator.onLine;
  return (
    <main className="flex min-h-screen flex-col items-center justify-center gap-4 bg-background p-8 text-center text-foreground">
      <div role="alert" className="max-w-md space-y-2">
        <h1 className="text-xl font-semibold">{offline ? "You're offline." : "A new version of TattooOS is out."}</h1>
        <p className="text-sm text-muted-foreground">
          {offline
            ? "Connect to the internet, then reload to open this page."
            : "Reload to open this page. If it still doesn't open, check your connection and try again."}
        </p>
      </div>
      <Button type="button" className="min-h-11" onClick={() => window.location.reload()}>Reload</Button>
    </main>
  );
}
