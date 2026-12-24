import type { ReactNode } from "react";
import { Link, useLocation, useSearchParams } from "react-router-dom";
import { readBookingLinkChoice } from "@/features/appointments/bookingLink";
import { readFlashDesignHandoff } from "@/features/appointments/flashDesignHandoff";
import { ClientPageBackLink } from "@/features/public/components/ClientPageBackLink";
import { ClientPageLayout } from "@/features/public/components/ClientPageLayout";
import { PublicPageProblem } from "@/features/public/components/PublicPageProblem";
import { PublicThemeScope } from "@/features/public/components/PublicThemeScope";
import { BOOK_BUTTON } from "@/features/public/components/studio-page/linkStyles";
import { NoOnlineBooking } from "@/features/public/components/studio-page/StudioContact";
import {
  useGetPublicBookingArtistsQuery, useGetPublicDepositRuleQuery, useGetPublicServicesQuery, useGetPublicStudioQuery,
  type PublicStudioResponse,
} from "@/features/public/publicApi";
import { CONTAINER } from "@/features/public/publicLayout";
import { readWaitlistClaimHandoff } from "@/features/waitlist/waitlistClaim";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { GuestBookAppointmentForm } from "./GuestBookAppointmentForm";
import { GuestBookingHeading } from "./GuestBookingIntro";
import { GUEST_COLUMNS } from "./guestBookingLayout";

/**
 * /book for a visitor who isn't signed in, in the ink look of the page they came from (STUDIO-ARTIST-BOOK, 23 Dec 2026).
 * With ?studio=<slug> it is guest checkout (Decision #1): no verification banner (nothing to verify yet) and no bookings.
 */
export function GuestBookPage({ slug }: { slug: string }) {
  return <PublicThemeScope theme="public-ink"><GuestBooking key={slug} slug={slug} /></PublicThemeScope>;
}

function GuestBooking({ slug }: { slug: string }) {
  // C09: a guest arriving from a waitlist claim page carries the offer in router state; a flash design comes the same way.
  const { state } = useLocation();
  const [searchParams] = useSearchParams();
  const { currentData: studio, error, isFetching, refetch } = useGetPublicStudioQuery(slug);
  // The form's own lists, asked for beside the studio and not after it. Without the artists the form can't tell whether
  // to ask for one, so it waits for them; if they fail, the form shows the question.
  const { isLoading: loadingArtists } = useGetPublicBookingArtistsQuery(slug);
  useGetPublicServicesQuery(slug);
  useGetPublicDepositRuleQuery(slug);

  if (!studio) {
    return error
      ? <PublicPageProblem what="studio" path="/book" error={error} retrying={isFetching} onRetry={() => void refetch()} />
      : <GuestBookSkeleton />;
  }
  if (!studio.showBookingCta) {
    return (
      <GuestBookShell studio={studio}>
        <GuestBookingHeading />
        <div className="max-w-md rounded-lg border border-rule bg-card p-4 page-md:p-6"><NoOnlineBooking studio={studio} /></div>
      </GuestBookShell>
    );
  }
  if (loadingArtists) return <GuestBookSkeleton />;

  return (
    <GuestBookShell studio={studio}>
      <GuestBookAppointmentForm
        slug={slug}
        waitlistClaim={readWaitlistClaimHandoff(state)}
        flashDesign={readFlashDesignHandoff(state)}
        link={readBookingLinkChoice(searchParams)}
      />
    </GuestBookShell>
  );
}

function GuestBookShell({ studio, children }: { studio: PublicStudioResponse; children: ReactNode }) {
  useDocumentMeta({ title: `Book at ${studio.name} — TattooOS`, canonical: "/book" });
  return (
    <ClientPageLayout>
      <div className={cn(CONTAINER, "pt-3 pb-18")}>
        <ClientPageBackLink to={`/s/${studio.slug}`} label={studio.name} always />
        {children}
      </div>
    </ClientPageLayout>
  );
}

function GuestBookSkeleton() {
  useDocumentMeta({ title: "Book — TattooOS", canonical: "/book" });
  return (
    <ClientPageLayout>
      <div role="status" aria-label="Loading the booking form" className={cn(CONTAINER, "pt-3 pb-18")}>
        <div className="flex h-11 items-center"><Skeleton className="h-4 w-28" /></div>
        <div className="space-y-3 pt-2 pb-6 page-lg:pb-8">
          <Skeleton className="h-9 w-80 max-w-full page-md:h-11" />
          <Skeleton className="h-5 w-[30rem] max-w-full" />
        </div>
        <div className={GUEST_COLUMNS}>
          <Skeleton className="h-52 w-full page-lg:col-start-2 page-lg:row-start-1 page-lg:h-80" />
          <div className="space-y-6 page-lg:col-start-1 page-lg:row-start-1 page-lg:max-w-[47.5rem]">
            <Skeleton className="h-8 w-40" />
            <Skeleton className="h-64 w-full" />
            <Skeleton className="h-40 w-full" />
          </div>
        </div>
      </div>
    </ClientPageLayout>
  );
}

/** Without a studio there is nothing to book against. The signed-in form says the same to a client with no studio yet. */
export function NoStudioBookPage() {
  useDocumentMeta({ title: "Book — TattooOS", canonical: "/book" });
  return (
    <PublicThemeScope theme="public-ink">
      <ClientPageLayout>
        <div className={cn(CONTAINER, "pt-12 pb-24 page-md:pt-16")}>
          <GuestBookingHeading lead="You haven’t chosen a studio yet. Browse studios to book your first appointment." />
          <Button wrapLabel className={cn(BOOK_BUTTON, "px-6 page-md:w-auto")} asChild><Link to="/discover?tab=studios">Browse studios</Link></Button>
        </div>
      </ClientPageLayout>
    </PublicThemeScope>
  );
}
