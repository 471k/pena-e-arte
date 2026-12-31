import { useMemo } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { ArrowLeft, RotateCw, UserPlus } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useGoBack } from "@/shared/hooks/useGoBack";
import { Role } from "@/shared/types/roles";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetArtistsQuery, useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { EmptyState } from "@/features/dashboard/components/EmptyState";
import { STAFF_BOOKING_PATH, readStaffBookingLink } from "../staffBookingLink";
import { StaffBookAppointmentForm } from "./StaffBookAppointmentForm";

/** /appointments/new: an owner or an artist books for a client (STAFF-BOOKING). */
export function StaffBookAppointmentPage() {
  useDocumentMeta({ title: "New appointment — TattooOS", canonical: STAFF_BOOKING_PATH });
  const goBack = useGoBack("/schedule");
  const [searchParams] = useSearchParams();
  const link = useMemo(() => readStaffBookingLink(searchParams), [searchParams]);

  // An artist books only for themselves, so theirs is the one calendar; anyone else chooses among the active artists.
  const ownCalendar = useAppSelector((s) => s.auth.role) === Role.Artist;
  const mine = useGetMyArtistQuery(undefined, { skip: !ownCalendar });
  const all = useGetArtistsQuery(undefined, { skip: ownCalendar });
  const query = ownCalendar ? mine : all;
  const artists = useMemo(
    () => (ownCalendar ? (mine.data ? [mine.data] : undefined) : all.data?.filter((a) => a.isActive)),
    [ownCalendar, mine.data, all.data],
  );

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button variant="ghost" size="sm" onClick={goBack} className="gap-1.5">
          <ArrowLeft className="h-4 w-4" aria-hidden="true" />
          Back
        </Button>
      </header>

      <main className="mx-auto max-w-xl space-y-6 px-4 py-8">
        <div className="space-y-1">
          {/* The long word has to fit on a 320px phone with the text at 200%. */}
          <h1 className="text-[clamp(1.25rem,7vw,1.5rem)] font-semibold leading-8 tracking-tight [overflow-wrap:anywhere]">New appointment</h1>
          <p className="text-sm text-muted-foreground">For a client who called, wrote or came in. It&apos;s confirmed at once.</p>
        </div>

        {artists === undefined ? (
          query.isError && !query.isFetching ? (
            <div role="alert" className="flex flex-col items-start gap-3">
              <p className="text-sm text-destructive-text">
                {ownCalendar ? "Couldn't load your artist profile." : "Couldn't load the studio's artists."} Check your connection
                and try again.
              </p>
              <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => void query.refetch()}>
                <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
                Try again
              </Button>
            </div>
          ) : (
            <div role="status" aria-label="Loading the form" className="space-y-4">
              <Skeleton className="h-10 w-full" />
              <Skeleton className="h-10 w-full" />
              <Skeleton className="h-32 w-full" />
            </div>
          )
        ) : artists.length === 0 ? (
          <EmptyState
            icon={UserPlus}
            title="No artist to book yet"
            description="Every appointment needs an artist. Add one, or add yourself, and set their working hours."
            actions={<Button asChild wrapLabel variant="outline" className="min-h-10"><Link to="/artists">Open Artists</Link></Button>}
          />
        ) : (
          // A new address (another client or artist) starts a new form.
          <StaffBookAppointmentForm key={searchParams.toString()} artists={artists} ownCalendar={ownCalendar} link={link} />
        )}
      </main>
    </div>
  );
}
