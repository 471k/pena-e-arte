import { lazy, Suspense, type ComponentType, type ReactElement } from "react";
import { List, Map as MapIcon } from "lucide-react";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import type { DiscoverView } from "../discoverLocation";
import { MAP_CHUNK_ERROR, VIEW_LABEL, VIEW_LIST, VIEW_MAP } from "../discoverCopy";
import { DiscoverErrorState } from "./DiscoverStates";
import type { DiscoverMapProps } from "./DiscoverMap";

// The List / Map switch and the map it opens (DISCOVER-FIXES D7, 19 Dec 2026).

const VIEWS = [
  { value: "list", label: VIEW_LIST, Icon: List },
  { value: "map",  label: VIEW_MAP,  Icon: MapIcon },
] as const;

interface ViewSwitchProps {
  view:         DiscoverView;
  onViewChange: (view: DiscoverView) => void;
  className?:   string;
}

export function ViewSwitch({ view, onViewChange, className }: ViewSwitchProps): ReactElement {
  return (
    <div role="group" aria-label={VIEW_LABEL} className={cn("flex-wrap rounded-md border border-border p-[3px]", className)}>
      {VIEWS.map(({ value, label, Icon }) => {
        const on: boolean = value === view;
        return (
          <button
            key={value}
            type="button"
            aria-pressed={on}
            onClick={() => onViewChange(value)}
            className={cn(
              "inline-flex min-h-9 items-center gap-1.5 rounded-sm px-[12px] text-sm transition-colors",
              "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring",
              on ? "bg-foreground font-semibold text-background" : "text-foreground hover:bg-accent hover:text-accent-foreground",
            )}
          >
            <Icon className="h-4 w-4 shrink-0" aria-hidden="true" />
            {label}
          </button>
        );
      })}
    </div>
  );
}

/** The map's code couldn't be fetched: no connection, or a tab older than the last release. A fresh page has it. */
function MapUnavailable(): ReactElement {
  return <DiscoverErrorState message={MAP_CHUNK_ERROR} onRetry={() => window.location.reload()} />;
}

// On demand, so a visitor who never opens the map doesn't fetch it.
const DiscoverMap = lazy<ComponentType<DiscoverMapProps>>(() =>
  import("./DiscoverMap").then((module) => ({ default: module.DiscoverMap }), () => ({ default: MapUnavailable })));

export function MapView(props: DiscoverMapProps): ReactElement {
  return (
    <Suspense fallback={<Skeleton className="h-[60vh] min-h-[360px] rounded-md bg-muted page-md:h-[640px]" />}>
      <DiscoverMap {...props} />
    </Suspense>
  );
}
