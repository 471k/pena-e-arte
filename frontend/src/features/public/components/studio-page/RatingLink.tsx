import type { MouseEvent } from "react";
import { StarRating } from "@/shared/components/ui/StarRating";
import { cn } from "@/shared/utils/cn";

/** The id of the reviews on a studio's page, where the rating under its name leads. */
export const REVIEWS_ID = "reviews";

export function RatingLink({ averageRating, reviewCount, onPhoto = false }: {
  averageRating: number | null; reviewCount: number; onPhoto?: boolean;
}) {
  // Scrolls without a new history entry: with one, the page's own Back link would only undo the jump.
  function showReviews(event: MouseEvent<HTMLAnchorElement>): void {
    const reviews = document.getElementById(REVIEWS_ID);
    if (!reviews) return;
    event.preventDefault();
    reviews.scrollIntoView({ block: "start" });
    reviews.focus({ preventScroll: true });
  }

  return (
    <a
      href={`#${REVIEWS_ID}`}
      onClick={showReviews}
      className={cn(
        "inline-flex min-h-11 max-w-full flex-wrap items-center gap-x-2 rounded-sm underline-offset-4 hover:underline",
        "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring",
        onPhoto ? "text-white" : "text-muted-foreground hover:text-foreground",
      )}
    >
      <StarRating value={Math.round(averageRating ?? 0)} />
      <span>{averageRating?.toFixed(1)} · {reviewCount} review{reviewCount !== 1 ? "s" : ""}</span>
    </a>
  );
}
