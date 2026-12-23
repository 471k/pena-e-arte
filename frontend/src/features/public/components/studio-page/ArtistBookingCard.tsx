import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { visitorOnAnotherClock } from "../../studioOpenStatus";
import { BOOK_BUTTON } from "./linkStyles";
import { NextOpenTimeLines } from "./NextOpenTimeLines";
import { useMinuteNow } from "./useMinuteNow";
import { hasPlaceForTime, type NextOpenTime } from "./useNextOpenTime";

/**
 * When the artist's next open time is, and Book. Below page-lg the pinned bar carries the button (QuickBookBar), so here
 * it shows only for large text, where the bar isn't pinned. TODO(marketing): new words.
 */
export function ArtistBookingCard({ next, timeZone, bookTo, label }: {
  next: NextOpenTime; timeZone: string | null | undefined; bookTo: string; label: string;
}) {
  const now = useMinuteNow();
  const button = <Button wrapLabel className={BOOK_BUTTON} asChild><Link to={bookTo}>{label}</Link></Button>;
  const localTime = hasPlaceForTime(next) && visitorOnAnotherClock(now, timeZone)
    && <p className="text-sm text-muted-foreground">Times are the studio’s local time.</p>;

  return (
    <>
      <div className="space-y-4 rounded-lg border border-rule bg-card p-5 max-page-lg:hidden">
        <NextOpenTimeLines next={next} />
        {button}
        {localTime}
      </div>
      <div className={cn("rounded-lg border border-rule bg-card px-4 page-lg:hidden", next.kind === "unknown" && "hidden @max-[20rem]:block")}>
        <NextOpenTimeLines next={next} row />
        <div className="hidden py-3 @max-[20rem]:block">{button}</div>
        {localTime && <div className="pb-3">{localTime}</div>}
      </div>
    </>
  );
}
