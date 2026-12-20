import type { ComponentType, ReactElement } from "react";
import { ErrorBoundary } from "@/shared/components/ErrorBoundary";
import { isReloading } from "./chunkReload";
import { PageFallback } from "./PageFallback";

/** A page's code could not be fetched. RouteError.tsx has its screen. */
export class PageLoadError extends Error {
  constructor(page: string, cause: unknown) {
    super(`Could not load ${page}`, { cause });
    this.name = "PageLoadError";
  }
}

/** How long a page waits for the reload that chunkReload.ts started. The browser may hold it back ("Leave site?"). */
const RELOAD_WAIT_MS = 5_000;

interface LazyPage {
  lazy:                   () => Promise<{ Component: ComponentType }>;
  hydrateFallbackElement: ReactElement;
}

/**
 * A route whose page is fetched when the route is first opened (PAGES-ON-DEMAND, 20 Dec 2026); spread it into the route.
 * Import the page's own file, never its feature's index: an index makes every page it exports one download.
 *
 * - The page gets its own ErrorBoundary, as every route gave it. `wrap` goes inside it: a theme scope, a guard.
 * - On a first load the guards and the layout around the page show at once, with PageFallback in the page's place.
 *   After that the router keeps the open page until the next one is ready (NavigationProgress.tsx).
 */
export function lazyPage<Name extends string>(
  load: () => Promise<{ [Key in Name]: ComponentType }>,
  name: Name,
  wrap: (page: ReactElement) => ReactElement = (page) => page,
): LazyPage {
  async function lazy(): Promise<{ Component: ComponentType }> {
    let Page: ComponentType;
    try {
      Page = (await load())[name];
    } catch (cause) {
      if (isReloading()) await new Promise<void>((resolve) => { setTimeout(resolve, RELOAD_WAIT_MS); });
      throw new PageLoadError(name, cause);
    }
    const Component = (): ReactElement => <ErrorBoundary>{wrap(<Page />)}</ErrorBoundary>;
    Component.displayName = `lazyPage(${name})`;
    return { Component };
  }
  return { lazy, hydrateFallbackElement: wrap(<PageFallback />) };
}
