import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import type { PublicStudioResponse } from "../../publicApi";
import { visitorOnAnotherClock } from "../../studioOpenStatus";
import { BOOK_BUTTON } from "./linkStyles";
import { NextOpenTimeLines } from "./NextOpenTimeLines";
import { NoOnlineBooking, StudioQuestions } from "./StudioContact";
import { studioContactWays } from "./studioContactWays";
import { StudioHoursDetails, StudioHoursPanel } from "./StudioHours";
import { studioHoursView } from "./studioHoursView";
import { useMinuteNow } from "./useMinuteNow";
import { hasPlaceForTime, type NextOpenTime } from "./useNextOpenTime";

const CARD = "divide-y divide-rule rounded-lg border border-rule bg-card";
const LOCAL_TIME = "Times are the studio’s local time.";

interface StudioBookingProps {
  studio: PublicStudioResponse;
  next:   NextOpenTime;
  bookTo: string;
}

/** The card beside the page, from page-lg up: when, Book, the hours and whom to ask. Without a bookable artist it says so. */
export function StudioSideCard({ studio, next, bookTo }: StudioBookingProps) {
  const now = useMinuteNow();
  const hours = studioHoursView(studio, now);
  const showsTimes = hasPlaceForTime(next) || !!hours?.week;

  return (
    <div className={cn(CARD, "px-6 py-1 [&>*]:py-5")}>
      {studio.showBookingCta ? (
        <div className="space-y-4">
          <NextOpenTimeLines next={next} />
          <Button wrapLabel className={BOOK_BUTTON} asChild><Link to={bookTo}>Book an appointment</Link></Button>
        </div>
      ) : (
        <NoOnlineBooking studio={studio} />
      )}
      {hours && <StudioHoursPanel view={hours} />}
      {showsTimes && visitorOnAnotherClock(now, studio.timezone) && <p className="text-sm text-muted-foreground">{LOCAL_TIME}</p>}
      {studio.showBookingCta && studioContactWays(studio).length > 0 && (
        <section aria-labelledby="questions-heading">
          <h2 id="questions-heading" className="font-semibold">Questions?</h2>
          <StudioQuestions studio={studio} />
        </section>
      )}
    </div>
  );
}

/**
 * The same below page-lg, in one box under the top. Its Book button shows only where the pinned bar doesn't
 * (QuickBookBar lets go for large text at the same width), so a phone always has exactly one.
 */
export function StudioPhoneBox({ studio, next, bookTo }: StudioBookingProps) {
  const now = useMinuteNow();
  const hours = studioHoursView(studio, now);
  const showsTimes = hasPlaceForTime(next) || !!hours?.week;
  const bookable = studio.showBookingCta;
  // The part with the next open time holds only the large-text button when there is no time to name; then it, or the
  // whole box when it has nothing else either, waits for large text.
  const onlyButton = bookable && next.kind === "unknown";

  return (
    <div className={cn(CARD, "px-4", onlyButton && hours === null && "hidden @max-[20rem]:block")}>
      {bookable ? (
        <div className={cn(onlyButton && "hidden @max-[20rem]:block")}>
          <NextOpenTimeLines next={next} row />
          <div className="hidden py-3 @max-[20rem]:block">
            <Button wrapLabel className={BOOK_BUTTON} asChild><Link to={bookTo}>Book an appointment</Link></Button>
          </div>
        </div>
      ) : (
        <div className="py-4"><NoOnlineBooking studio={studio} /></div>
      )}
      {hours && <StudioHoursDetails view={hours} />}
      {showsTimes && visitorOnAnotherClock(now, studio.timezone) && <p className="py-3 text-sm text-muted-foreground">{LOCAL_TIME}</p>}
    </div>
  );
}
