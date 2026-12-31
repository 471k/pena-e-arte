import { Link, Navigate, useSearchParams } from "react-router-dom";
import { ChevronLeft } from "lucide-react";
import { Card, CardContent, CardHeader } from "@/shared/components/ui/card";
import { BookingWidget } from "@/features/booking/components/BookingWidget";
import { GuestBookPage, NoStudioBookPage } from "@/features/booking/components/GuestBookPage";
import { NoOnlineBooking } from "@/features/public/components/studio-page/StudioContact";
import { useGetPublicStudioQuery, type PublicStudioResponse } from "@/features/public/publicApi";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useAppSelector } from "@/app/hooks";
import { ConfirmEmailNotice } from "@/features/auth/components/ConfirmEmailNotice";
import { Role } from "@/shared/types/roles";
import { getRoleRedirectPath } from "@/app/router";
import { BookAppointmentForm } from "./BookAppointmentForm";

export function BookPage() {
  const role = useAppSelector((s) => s.auth.role);
  const [searchParams] = useSearchParams();
  const studioSlug = searchParams.get("studio");

  // Unauthenticated: guest checkout branch (Decision #1/#13, Part 5c).
  if (!role) {
    return studioSlug ? <GuestBookPage slug={studioSlug} /> : <NoStudioBookPage />;
  }

  // Preserve the pre-existing router-level restriction (RoleGuard allowedRoles=[Client,
  // Admin]) now that /book is reachable outside that guard — Artist/Owner still redirect
  // to their own home, unchanged from before this feature.
  if (role !== Role.Client && role !== Role.Admin) {
    return <Navigate to={getRoleRedirectPath(role)} replace />;
  }

  return <AuthenticatedBookPage />;
}

/** The studio a signed-in client would book at, when nobody there can be booked: the link's, else their own. */
function useClosedStudio(): PublicStudioResponse | null {
  const isClient = useAppSelector((s) => s.auth.role === Role.Client);
  const tenantId = useAppSelector((s) => s.auth.tenantId);
  const [searchParams] = useSearchParams();
  const linkedSlug = searchParams.get("studio");
  const { data: ownStudio } = useGetMyStudioQuery(undefined, { skip: !isClient || !!linkedSlug || !tenantId });
  const slug = linkedSlug ?? ownStudio?.slug ?? "";
  const { currentData: studio } = useGetPublicStudioQuery(slug, { skip: !isClient || !slug });
  return studio?.showBookingCta === false ? studio : null;
}

function AuthenticatedBookPage() {
  useDocumentMeta({ title: "Book — TattooOS", canonical: "/book" });
  const closedStudio = useClosedStudio();

  return (
    <BookingWidget>
      <main className="bg-background flex items-start justify-center px-4 py-12">
        <div className="w-full max-w-md space-y-6">

          <Link
            to="/"
            className="inline-flex items-center gap-1 text-xs text-muted-foreground
                       hover:text-foreground transition-colors"
          >
            <ChevronLeft className="h-3.5 w-3.5" aria-hidden="true" />
            Back
          </Link>

          <ConfirmEmailNotice about="records" layout="box" />

          <Card>
            <CardHeader className="pb-2">
              <h1 className="text-base font-semibold tracking-tight">Book an appointment</h1>
              {!closedStudio && (
                <p className="text-xs text-muted-foreground">
                  Send a request, and the studio replies within 24 hours.
                </p>
              )}
            </CardHeader>
            <CardContent>
              {closedStudio ? <NoOnlineBooking studio={closedStudio} /> : <BookAppointmentForm />}
            </CardContent>
          </Card>

          {/* C01: the bookings list moved to the client's home, /my-appointments. */}
          <p className="text-center text-xs text-muted-foreground">
            <Link to="/my-appointments" className="underline hover:text-foreground">See my bookings</Link>
          </p>
        </div>
      </main>
    </BookingWidget>
  );
}
