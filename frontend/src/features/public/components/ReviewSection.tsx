import { useState, useEffect } from "react";
import { Link } from "react-router-dom";
import { toast } from "sonner";
import { MessageSquare, CheckCircle, BadgeCheck } from "lucide-react";
import { Button }   from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { StarRating, InteractiveStarRating } from "@/shared/components/ui/StarRating";
import { useRespondToReviewMutation } from "@/features/reviews/reviewsApi";
import { formatVisitDate } from "@/shared/utils/visitDate";
import {
  useGetStudioReviewsQuery,
  useGetArtistReviewsQuery,
  useGetPortfolioImageReviewsQuery,
  useGetReviewableStudioAppointmentsQuery,
  useGetReviewableArtistAppointmentsQuery,
  useCreateStudioReviewMutation,
  useCreateArtistReviewMutation,
  useCreatePortfolioImageReviewMutation,
  type ReviewResponse,
  type ReviewListResponse,
} from "../publicApi";

const PAGE_SIZE = 10;

// `in-data-client-page:` (ClientPageLayout): on a studio's or an artist's page the text is 16px, nothing is under 14px and
// a control is 44px high. In a photo's dialog, here and on Discover, which renders outside the page, all of it stays small.
const QUIET_BUTTON = `text-xs text-link hover:text-foreground transition-colors underline underline-offset-2
  in-data-client-page:min-h-11 in-data-client-page:text-base`;
const FIELD = `w-full resize-none rounded-md border bg-background px-3 py-2 text-sm focus:outline-hidden focus:ring-1 focus:ring-ring
  placeholder:text-muted-foreground in-data-client-page:text-base`;
const SMALL = "text-xs in-data-client-page:text-sm";
const BODY = "text-sm in-data-client-page:text-base";

function OwnerReplyForm({ reviewId }: { reviewId: string }) {
  const [expanded, setExpanded] = useState(false);
  const [text, setText]         = useState("");
  const [respond, { isLoading }] = useRespondToReviewMutation();

  if (!expanded) {
    return (
      <button
        type="button"
        onClick={() => setExpanded(true)}
        className={QUIET_BUTTON}
      >
        Reply
      </button>
    );
  }

  function handleSubmit() {
    if (text.trim().length === 0) return;
    void respond({ reviewId, response: text.trim() }).unwrap().then(() => {
      toast.success("Reply posted.");
      setExpanded(false);
      setText("");
    }).catch(() => {
      toast.error("Failed to post reply.");
    });
  }

  return (
    <div className="space-y-2 pt-1">
      <textarea
        aria-label="Write a reply"
        className={`min-h-[60px] ${FIELD}`}
        placeholder="Thank the client or address their feedback…"
        maxLength={2000}
        value={text}
        onChange={(e) => setText(e.target.value)}
      />
      <div className="flex items-center gap-2">
        <Button
          size="sm"
          onClick={handleSubmit}
          disabled={isLoading || text.trim().length === 0}
          className="bg-primary hover:bg-primary-hover text-primary-foreground disabled:opacity-50
                     in-data-client-page:h-11 in-data-client-page:text-base"
        >
          {isLoading ? "Posting…" : "Post reply"}
        </Button>
        <button
          type="button"
          onClick={() => { setExpanded(false); setText(""); }}
          className="text-xs text-muted-foreground hover:text-foreground transition-colors
                     in-data-client-page:min-h-11 in-data-client-page:px-2 in-data-client-page:text-base"
        >
          Cancel
        </button>
      </div>
    </div>
  );
}

function ReviewCard({ review, canRespond }: { review: ReviewResponse; canRespond?: boolean }) {
  return (
    <div className="py-4 border-b last:border-b-0 space-y-2 in-data-client-page:border-rule">
      <div className="flex items-start justify-between gap-2 flex-wrap">
        <div className="min-w-0 space-y-0.5">
          <div className="flex flex-wrap items-center gap-1.5">
            <span className={`min-w-0 font-medium [overflow-wrap:anywhere] ${BODY}`}>{review.authorName}</span>
            {review.isVerifiedBooking && (
              <span
                className="inline-flex items-center gap-0.5
                           text-[10px] font-medium text-link
                           px-1.5 py-0.5 rounded-full
                           bg-primary/10 border border-primary/20
                           in-data-client-page:gap-1 in-data-client-page:px-2 in-data-client-page:text-sm"
                title="This reviewer booked at this studio"
              >
                <BadgeCheck className="h-2.5 w-2.5 in-data-client-page:h-3.5 in-data-client-page:w-3.5" aria-hidden="true" />
                Verified client
              </span>
            )}
          </div>
          <StarRating value={review.rating} size="sm" />
        </div>
        <span className={`text-muted-foreground shrink-0 ${SMALL}`}>
          {new Date(review.createdAt).toLocaleDateString("en-US", {
            month: "short", day: "numeric", year: "numeric",
          })}
        </span>
      </div>
      <p className={`text-muted-foreground whitespace-pre-wrap leading-relaxed [overflow-wrap:anywhere] ${BODY}`}>
        {review.body}
      </p>

      {review.ownerResponse && (
        <div className="ml-4 mt-2 pl-3 border-l-2 border-border/50 space-y-1">
          <p className="text-[11px] font-medium text-muted-foreground uppercase tracking-wide
                        in-data-client-page:text-sm in-data-client-page:normal-case in-data-client-page:tracking-normal">
            Studio response
            {review.ownerResponseAt && (
              <span className="font-normal ml-1">
                · {new Date(review.ownerResponseAt).toLocaleDateString("en-US", {
                    month: "short", day: "numeric", year: "numeric",
                  })}
              </span>
            )}
          </p>
          <p className={`text-muted-foreground leading-relaxed whitespace-pre-wrap [overflow-wrap:anywhere] ${BODY}`}>
            {review.ownerResponse}
          </p>
        </div>
      )}

      {canRespond && !review.ownerResponse && (
        <OwnerReplyForm reviewId={review.id} />
      )}
    </div>
  );
}

function ReviewsSkeleton() {
  return (
    <div className="space-y-4" aria-label="Loading reviews">
      {Array.from({ length: 3 }).map((_, i) => (
        <div key={i} className="py-4 border-b space-y-2">
          <div className="flex items-center justify-between">
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-3.5 w-20" />
          </div>
          <Skeleton className="h-12 w-full" />
        </div>
      ))}
    </div>
  );
}

interface ReviewFormProps {
  slug:    string;
  token:   string | null;
  target:  "studio" | "artist" | "tattoo";
  imageId?: string;
}

function ReviewForm({ slug, token, target, imageId }: ReviewFormProps) {
  const [rating,  setRating]  = useState(0);
  const [body,    setBody]    = useState("");
  const [error,   setError]   = useState<string | null>(null);
  const [success, setSuccess] = useState(false);
  const [selectedAppointmentId, setSelectedAppointmentId] = useState("");

  // Studio/artist reviews require a completed appointment; portfolio-image reviews don't.
  const needsAppointment = target === "studio" || target === "artist";

  const { data: studioAppointments, isLoading: loadingStudioEligibility } =
    useGetReviewableStudioAppointmentsQuery(slug, { skip: !token || target !== "studio" });
  const { data: artistAppointments, isLoading: loadingArtistEligibility } =
    useGetReviewableArtistAppointmentsQuery(slug, { skip: !token || target !== "artist" });

  const eligibleAppointments   = target === "studio" ? studioAppointments : artistAppointments;
  const loadingEligibility     = target === "studio" ? loadingStudioEligibility : loadingArtistEligibility;
  // A one-shot boolean, not a reference-equality check against the previous
  // `eligibleAppointments` value — RTK Query hooks aren't guaranteed to return a
  // referentially-stable array/object on every render (some test mocks return a
  // fresh `[]` literal each call), which would make a `!==` comparison true on
  // every render and infinite-loop.
  const [hasAppliedDefaultSelection, setHasAppliedDefaultSelection] = useState(false);

  const [createStudioReview,         { isLoading: isStudioSubmitting }]  = useCreateStudioReviewMutation();
  const [createArtistReview,         { isLoading: isArtistSubmitting }]  = useCreateArtistReviewMutation();
  const [createPortfolioImageReview, { isLoading: isTattooSubmitting }]  = useCreatePortfolioImageReviewMutation();

  const isSubmitting = target === "studio"
    ? isStudioSubmitting
    : target === "artist"
    ? isArtistSubmitting
    : isTattooSubmitting;

  useEffect(() => {
    if (!success) return;
    const id = window.setTimeout(() => setSuccess(false), 4000);
    return () => window.clearTimeout(id);
  }, [success]);

  // Default to the most recent eligible visit — the list is already ordered
  // most-recent-first by the backend. Adjusting state during render (rather
  // than in an effect) avoids an extra post-effect render pass — React discards
  // this in-progress render and immediately restarts with the new state — see
  // https://react.dev/learn/you-might-not-need-an-effect#adjusting-some-state-when-a-prop-changes.
  if (!hasAppliedDefaultSelection && eligibleAppointments && eligibleAppointments.length > 0) {
    setHasAppliedDefaultSelection(true);
    if (!selectedAppointmentId) {
      setSelectedAppointmentId(eligibleAppointments[0].id);
    }
  }

  function handleSubmit() {
    if (needsAppointment && !selectedAppointmentId) {
      setError("Select which visit you're reviewing.");
      return;
    }
    if (rating === 0) { setError("Please select a star rating."); return; }
    if (body.trim().length < 10) { setError("Review must be at least 10 characters."); return; }

    setError(null);

    const promise = target === "studio"
      ? createStudioReview({ slug, appointmentId: selectedAppointmentId, rating, body: body.trim() }).unwrap()
      : target === "artist"
      ? createArtistReview({ slug, appointmentId: selectedAppointmentId, rating, body: body.trim() }).unwrap()
      : createPortfolioImageReview({ imageId: imageId ?? "", rating, body: body.trim() }).unwrap();

    promise
      .then(() => {
        setSuccess(true);
        setBody("");
        setRating(0);
        setSelectedAppointmentId("");
      })
      .catch((err: { status?: number }) => {
        if (err.status === 409) {
          setError("You have already reviewed that visit.");
        } else if (err.status === 400) {
          setError("That visit can no longer be reviewed. Please pick another.");
        } else {
          setError("Failed to submit review. Please try again.");
        }
      });
  }

  if (success) {
    return (
      <div
        role="status"
        aria-live="polite"
        className="flex items-center gap-2.5 rounded-lg border border-success-text/40 bg-success-text/10 px-4 py-3"
      >
        <CheckCircle className="h-4 w-4 shrink-0 text-success-text" aria-hidden="true" />
        <p className={`text-success-text ${BODY}`}>
          Review submitted — thank you!
        </p>
      </div>
    );
  }

  if (!token) {
    const returnUrl = target === "studio"
      ? `/s/${slug}`
      : target === "artist"
      ? `/artist/${slug}`
      : `/discover`;
    // One quiet line: most visitors are choosing a studio, not reviewing one. A photo's review needs no session.
    return (
      <p className={`text-muted-foreground ${BODY}`}>
        {needsAppointment && "Had a session here? "}
        <Link
          to={`/login?redirect=${encodeURIComponent(returnUrl)}`}
          className="rounded-sm font-medium text-link underline underline-offset-4 focus-visible:outline-hidden
                     focus-visible:ring-2 focus-visible:ring-ring
                     in-data-client-page:inline-flex in-data-client-page:min-h-11 in-data-client-page:items-center"
        >
          {needsAppointment ? "Sign in to leave a review" : "Sign in to review this tattoo"}
        </Link>
      </p>
    );
  }

  if (needsAppointment && loadingEligibility) {
    return <Skeleton className="h-24 w-full rounded-lg" />;
  }

  if (needsAppointment && (!eligibleAppointments || eligibleAppointments.length === 0)) {
    return (
      <div
        className="rounded-lg border bg-muted/20 px-5 py-6
                   flex flex-col items-center gap-2 text-center in-data-client-page:border-rule"
      >
        <p className={`text-muted-foreground ${BODY}`}>
          You can leave a review after a completed appointment
          {target === "studio" ? " at this studio." : " with this artist."}
        </p>
      </div>
    );
  }

  return (
    <div className="rounded-lg border p-4 space-y-3 bg-muted/30">
      <label htmlFor="review-body" className={`font-medium ${BODY}`}>
        Write a review
      </label>

      {needsAppointment && eligibleAppointments && eligibleAppointments.length > 1 && (
        <div className="space-y-1">
          <label htmlFor="review-appointment" className={`text-muted-foreground ${SMALL}`}>
            Which visit are you reviewing?
          </label>
          <select
            id="review-appointment"
            value={selectedAppointmentId}
            onChange={(e) => setSelectedAppointmentId(e.target.value)}
            className="w-full rounded-md border bg-background px-2.5 py-1.5 text-sm
                       focus:outline-hidden focus:ring-1 focus:ring-ring
                       in-data-client-page:min-h-12 in-data-client-page:text-base"
          >
            {eligibleAppointments.map((a) => (
              <option key={a.id} value={a.id}>{formatVisitDate(a)}</option>
            ))}
          </select>
        </div>
      )}

      <InteractiveStarRating
        value={rating}
        onChange={(r) => { setRating(r); setError(null); }}
      />

      <textarea
        id="review-body"
        aria-label="Write a review"
        className={`min-h-[80px] ${FIELD}`}
        placeholder="How was the experience? Quality of the work, cleanliness, communication…"
        maxLength={2000}
        value={body}
        onChange={(e) => setBody(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === "Enter" && !e.shiftKey) {
            e.preventDefault();
            handleSubmit();
          }
        }}
      />

      {error && (
        <p className={`text-destructive-text ${SMALL}`} role="alert">{error}</p>
      )}

      <Button
        size="sm"
        onClick={handleSubmit}
        disabled={isSubmitting || rating === 0 || (needsAppointment && !selectedAppointmentId)}
        aria-label="Post review"
        className="bg-primary hover:bg-primary-hover text-primary-foreground
                   disabled:opacity-50 disabled:cursor-not-allowed
                   in-data-client-page:h-12 in-data-client-page:px-5 in-data-client-page:text-base"
      >
        {isSubmitting ? "Posting…" : "Post Review"}
      </Button>
    </div>
  );
}

// Studio and artist reviews are tied to a completed appointment, so an empty list says who writes them. Photo reviews
// need no appointment and must not claim one.
const AFTER_APPOINTMENT = "No reviews yet. Reviews come from clients after a completed appointment.";

// The average and count above a list are the server's (the same rule and number as the page's own
// rating, over every review). Never recompute them from `reviews`: that is only the newest 50, and a
// client-side mean rounds differently, which is how one studio once showed 4.2 and 4.3 on one page.
function StudioReviewList({ slug, canRespond }: { slug: string; canRespond?: boolean }) {
  const { data, isLoading } = useGetStudioReviewsQuery(slug);
  return <ReviewList data={data} isLoading={isLoading} canRespond={canRespond} emptyText={AFTER_APPOINTMENT} />;
}

function ArtistReviewList({ slug, canRespond }: { slug: string; canRespond?: boolean }) {
  const { data, isLoading } = useGetArtistReviewsQuery(slug);
  return <ReviewList data={data} isLoading={isLoading} canRespond={canRespond} emptyText={AFTER_APPOINTMENT} />;
}

function PortfolioImageReviewList({ imageId, canRespond }: { imageId: string; canRespond?: boolean }) {
  const { data, isLoading } = useGetPortfolioImageReviewsQuery(imageId);
  return <ReviewList data={data} isLoading={isLoading} canRespond={canRespond} emptyText="No reviews yet." />;
}

function ReviewList({
  data,
  isLoading,
  canRespond,
  emptyText,
}: {
  data:        ReviewListResponse | undefined;
  isLoading:   boolean;
  canRespond?: boolean;
  emptyText:   string;
}) {
  const [showAll, setShowAll] = useState(false);
  const reviews: ReviewResponse[] | undefined = data?.reviews;
  const averageRating = data?.averageRating ?? null;
  const reviewCount   = data?.reviewCount ?? 0;

  const visible = !reviews
    ? []
    : showAll
    ? reviews
    : reviews.slice(0, PAGE_SIZE);

  const hiddenCount = (reviews?.length ?? 0) - visible.length;

  return (
    <>
      {averageRating !== null && reviewCount > 0 && (
        <div className="flex flex-wrap items-center gap-x-2 gap-y-1 pb-3">
          <StarRating value={Math.round(averageRating)} size="sm" />
          <span className={`font-semibold tabular-nums ${BODY}`}>
            {averageRating.toFixed(1)}
          </span>
          <span className={`text-muted-foreground ${SMALL}`}>
            · {reviewCount} review{reviewCount !== 1 ? "s" : ""}
          </span>
        </div>
      )}
      {isLoading ? (
        <ReviewsSkeleton />
      ) : !reviews || reviews.length === 0 ? (
        // No stars here: a row of faint ones reads as a rating of zero.
        <p className={`text-muted-foreground ${BODY}`}>{emptyText}</p>
      ) : (
        <div>
          {visible.map((r) => (
            <ReviewCard key={r.id} review={r} canRespond={canRespond} />
          ))}

          {!showAll && hiddenCount > 0 && (
            <button
              type="button"
              onClick={() => setShowAll(true)}
              className="mt-3 w-full py-2.5 text-xs text-muted-foreground
                         hover:text-foreground border border-border/40
                         rounded-md transition-colors
                         in-data-client-page:min-h-12 in-data-client-page:border-border in-data-client-page:text-base"
            >
              Show {hiddenCount} more review{hiddenCount !== 1 ? "s" : ""}
            </button>
          )}
        </div>
      )}
    </>
  );
}

interface Props {
  slug:        string;
  target:      "studio" | "artist" | "tattoo";
  token:       string | null;
  imageId?:    string;
  canRespond?: boolean;
}

export function ReviewSection({ slug, target, token, imageId, canRespond }: Props) {
  return (
    <section className="space-y-4" aria-labelledby="reviews-heading">
      <div className="flex items-center gap-2">
        <MessageSquare className="h-5 w-5 text-muted-foreground/70 in-data-client-page:hidden" aria-hidden="true" />
        <h2
          id="reviews-heading"
          className="text-lg font-semibold in-data-client-page:text-2xl in-data-client-page:leading-tight in-data-client-page:tracking-[-0.01em]"
        >
          Reviews
        </h2>
      </div>

      {target === "studio"
        ? <StudioReviewList   slug={slug} canRespond={canRespond} />
        : target === "artist"
        ? <ArtistReviewList   slug={slug} canRespond={canRespond} />
        : <PortfolioImageReviewList imageId={imageId ?? ""} canRespond={canRespond} />}

      <div className="pt-4 border-t border-border/40 in-data-client-page:border-t-0 in-data-client-page:pt-0">
        <ReviewForm slug={slug} token={token} target={target} imageId={imageId} />
      </div>
    </section>
  );
}
