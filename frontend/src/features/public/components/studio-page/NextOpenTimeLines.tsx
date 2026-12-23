import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import type { NextOpenTime } from "./useNextOpenTime";

/**
 * "Next open time" and the time. Two lines in a card; `row` puts them side by side, for the box on a phone. The space
 * is there from the start, so what stands below doesn't move when the answer arrives. TODO(marketing): new words.
 */
export function NextOpenTimeLines({ next, row = false }: { next: NextOpenTime; row?: boolean }) {
  if (next.kind === "unknown") return null;
  return (
    <div className={cn(row && "flex min-h-12 flex-wrap items-center justify-between gap-x-3 py-2")}>
      <p className="text-muted-foreground">Next open time</p>
      {next.kind === "loading"
        ? <Skeleton className={cn("w-40 max-w-full", row ? "h-6" : "h-[1.75rem]")} data-testid="next-open-time-loading" />
        : (
          <p className={cn("font-semibold", !row && "text-xl leading-[1.75rem]")}>
            {next.kind === "at" ? next.text : "None in the next 60 days"}
          </p>
        )}
    </div>
  );
}
