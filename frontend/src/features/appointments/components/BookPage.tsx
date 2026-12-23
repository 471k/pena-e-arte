import { Link, Navigate, useSearchParams } from "react-router-dom";
import { AlertTriangle, ChevronLeft, X } from "lucide-react";
import { useState } from "react";
import { Card, CardContent, CardHeader } from "@/shared/components/ui/card";
import { BookingWidget } from "@/features/booking/components/BookingWidget";
import { GuestBookPage, NoStudioBookPage } from "@/features/booking/components/GuestBookPage";
import { NoOnlineBooking } from "@/features/public/components/studio-page/StudioContact";
import { useGetPublicStudioQuery, type PublicStudioResponse } from "@/features/public/publicApi";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useAppSelector } from "@/app/hooks";
import { useResendVerificationEmailMutation } from "@/features/auth/authApi";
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

  const user        = useAppSelector((s) => s.auth.user);
  const needsVerify = user != null && user.emailVerified === false;
  const [dismissed, setDismissed] = useState(false);
  const [resend, { isLoading: isResending, isSuccess: resentOk }] =
    useResendVerificationEmailMutation();

  return (
    <BookingWidget>
      <div className="bg-background flex items-start justify-center px-4 py-12">
        <div className="w-full max-w-md space-y-6">

          <Link
            to="/"
            className="inline-flex items-center gap-1 text-xs text-muted-foreground
                       hover:text-foreground transition-colors"
          >
            <ChevronLeft className="h-3.5 w-3.5" aria-hidden="true" />
            Back
          </Link>

          {needsVerify && !dismissed && (
            <div
              role="alert"
              // Matches the established alert-banner pattern used elsewhere (ReadOnlyBanner,
              // LoginPage, DashboardPage's SubscriptionBanner): a mid-tone amber-500 at low
              // opacity for border/bg works in both themes unmodified, with only the TEXT
              // needing a light/dark split. The previous amber-950/amber-800/amber-300
              // combination here was tuned for dark mode only — in light mode (now actually
              // exercised by e2e's chromium-light project) it rendered near-invisible pale
              // yellow text on a muddy tan background (measured 1.03:1 and 1.14:1, both far
              // under WCAG AA's 4.5:1). Fixed 2026-09-05.
              className="relative rounded-lg border border-amber-500/30 bg-amber-500/10
                         px-4 py-3 text-sm flex items-start gap-3"
            >
              <AlertTriangle
                className="h-4 w-4 mt-0.5 shrink-0 text-amber-800 dark:text-amber-400"
                aria-hidden="true"
              />
              <div className="flex-1 space-y-1">
                {resentOk ? (
                  <p className="text-amber-800 dark:text-amber-400">
                    Verification email sent — check your inbox.
                  </p>
                ) : (
                  <>
                    <p className="text-amber-800 dark:text-amber-400">
                      Please verify your email address to complete bookings.
                    </p>
                    <button
                      type="button"
                      onClick={() => void resend()}
                      disabled={isResending}
                      className="text-xs text-amber-800 hover:text-amber-900 dark:text-amber-400
                                 dark:hover:text-amber-300 underline underline-offset-2
                                 transition-colors disabled:opacity-60"
                    >
                      {isResending ? "Sending…" : "Resend verification email"}
                    </button>
                  </>
                )}
              </div>
              <button
                type="button"
                onClick={() => setDismissed(true)}
                aria-label="Dismiss email verification reminder"
                className="text-warning-text/80 hover:text-warning-text dark:text-amber-400/60
                           dark:hover:text-amber-400 transition-colors"
              >
                <X className="h-4 w-4" aria-hidden="true" />
              </button>
            </div>
          )}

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
      </div>
    </BookingWidget>
  );
}
