import { useEffect, useRef, type ReactElement } from "react";
import { Navigate, Outlet, ScrollRestoration, createBrowserRouter, useLocation, useNavigate } from "react-router-dom";
import type { Location, RouteObject } from "react-router-dom";
import { HomePage } from "@/features/public/components/HomePage";
import { NotFoundPage } from "@/features/public/components/NotFoundPage";
import { PublicThemeScope } from "@/features/public/components/PublicThemeScope";
import { PublicAssistant } from "@/features/support/components/PublicAssistant";
import { asksForRequest, REQUEST_SEARCH } from "@/features/support/requestLink";
import { SupportViewWriteGuard } from "@/shared/components/SupportViewWriteGuard";
import { SUPPORT_VIEW_HOME } from "@/shared/hooks/useSupportView";
import { ImpersonationBanner } from "@/shared/components/ImpersonationBanner";
import { ClientLayout } from "@/layouts/ClientLayout";
import { ArtistLayout } from "@/layouts/ArtistLayout";
import { OwnerLayout } from "@/layouts/OwnerLayout";
import { AdminLayout } from "@/layouts/AdminLayout";
import { Role } from "@/shared/types/roles";
import { logout } from "@/features/auth/authSlice";
import { clearSessionExpired, clearImpersonationSessionExpired, clearSecondStepRequired } from "@/features/ui/uiSlice";
import { useAppDispatch, useAppSelector } from "./hooks";
import { prefetchPage } from "./chunkReload";
import { lazyPage } from "./lazyPage";
import { NavigationProgress } from "./NavigationProgress";
import { PageFallback } from "./PageFallback";
import { RouteError } from "./RouteError";
import { toast } from "sonner";

// PAGES-ON-DEMAND (20 Dec 2026): the first script carries the shell (the layouts, the guards), the home page and
// "Page not found"; every other page is fetched when it is opened. A page imported here the usual way, or any feature
// index, brings its code back into the first script.

const loadDiscover = () => import("@/features/public/components/DiscoverPage");
/** Each role's first page, fetched as soon as the person has signed in. */
const ROLE_HOME_PAGES: Record<Role, () => Promise<unknown>> = {
  [Role.Client]: () => import("@/features/appointments/components/MyBookingsPage"),
  [Role.Artist]: () => import("@/features/today/components/TodayPage"),
  [Role.Owner]:  () => import("@/features/dashboard/components/DashboardPage"),
  [Role.Admin]:  () => import("@/features/platform/components/AdminDashboardPage"),
};

const inPublicTheme = (page: ReactElement): ReactElement => <PublicThemeScope>{page}</PublicThemeScope>;
const inInk = (page: ReactElement): ReactElement => <PublicThemeScope theme="public-ink">{page}</PublicThemeScope>;
const inWriteGuard = (page: ReactElement): ReactElement => <SupportViewWriteGuard>{page}</SupportViewWriteGuard>;

// The login page, told where to come back to (LoginPage honours ?redirect= after sign-in), so a
// link from an email or a bookmark still opens its page once the person has signed in.
export function loginPathFor(location: Pick<Location, "pathname" | "search">, reason?: string): string {
  const params = new URLSearchParams();
  if (reason) params.set("reason", reason);
  const target = location.pathname + location.search;
  if (location.pathname !== "/" && !location.pathname.startsWith("/login")) params.set("redirect", target);
  const query = params.toString();
  return query ? `/login?${query}` : "/login";
}

/** A redirect whose page may still have to be fetched, from a place with no page of its own to show meanwhile. */
function Redirect({ to }: { to: string }) {
  return (
    <>
      <Navigate to={to} replace />
      <PageFallback />
    </>
  );
}

export function RoleGuard({ allowedRoles }: { allowedRoles: Role[] }) {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  const location = useLocation();

  if (!role) return <Redirect to={loginPathFor(location)} />;
  if (!allowedRoles.includes(role)) return <Redirect to={getRoleRedirectPath(role, impersonating)} />;

  return <Outlet />;
}

// While an admin holds an active Support Impersonation session, their effective "home" is
// the studio they're viewing (the owner dashboard), not the platform admin console — the
// whole point of the session is to browse studio-scoped pages. The "admin" role itself
// never changes (see AuthorizationExtensions.cs), so this is the one place that distinction
// has to be threaded through explicitly.
export function getRoleRedirectPath(role: Role, impersonating = false): string {
  // The schedule, not the dashboard: no dashboard read is on the server's support allow-list (D05).
  if (role === Role.Admin && impersonating) return SUPPORT_VIEW_HOME;
  switch (role) {
    // C01: a client's home is their bookings, like every other role's is a view of their own things.
    // It used to be /book, the booking form.
    case Role.Client: return "/my-appointments";
    // Today is the artist's daily entry point (E04a); the week view stays at /schedule.
    case Role.Artist: return "/today";
    case Role.Owner: return "/dashboard";
    case Role.Admin: return "/platform";
  }
}

/** The home page, which fetches Discover, where its main button leads, once the browser has nothing better to do. */
function SignedOutHome() {
  // Acceptable useEffect: a browser side effect, with no data in it.
  useEffect(() => {
    const run = (): void => prefetchPage(loadDiscover);
    // Safari has no requestIdleCallback.
    if (typeof window.requestIdleCallback !== "function") {
      const timer = setTimeout(run, 2_000);
      return () => clearTimeout(timer);
    }
    const idle: number = window.requestIdleCallback(run);
    return () => window.cancelIdleCallback(idle);
  }, []);
  return <HomePage />;
}

function IndexRedirect() {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  // Unauthenticated root visit now lands on the public Home surface (PENA-102)
  // instead of being bounced straight into /discover. Authenticated users still
  // go to their role home.
  // The email about a reply to a support request links to "/?chat=request": it leads through the sign-in to the person's
  // own first page, where the help window opens at the request (AssistantHost).
  const request: string = asksForRequest(useLocation().search) ? REQUEST_SEARCH : "";
  if (!role) return request ? <Redirect to={`/login?${new URLSearchParams({ redirect: `/${request}` })}`} /> : <SignedOutHome />;
  return <Redirect to={getRoleRedirectPath(role, impersonating) + request} />;
}

// Any URL no route matches gets a real "Page not found" instead of a silent redirect, so a broken
// link is visible and the user chooses where to go next.
function NotFoundRoute() {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  if (!role) return <PublicThemeScope><NotFoundPage homePath="/" homeLabel="Go to the home page" showDiscover /></PublicThemeScope>;
  return <NotFoundPage homePath={getRoleRedirectPath(role, impersonating)} homeLabel="Back to TattooOS" />;
}

const TWO_STEP_PATH = "/account/devices";

export function AppRoot() {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const location = useLocation();
  const sessionExpired = useAppSelector((s) => s.ui.sessionExpired);
  const impersonationSessionExpired = useAppSelector((s) => s.ui.impersonationSessionExpired);
  const secondStepRequired = useAppSelector((s) => s.ui.secondStepRequired);

  useEffect(() => {
    if (sessionExpired) {
      dispatch(clearSessionExpired());
      dispatch(logout());
      navigate(loginPathFor(location, "session_expired"), { replace: true });
    }
  }, [sessionExpired, location, dispatch, navigate]);

  useEffect(() => {
    if (impersonationSessionExpired) {
      dispatch(clearImpersonationSessionExpired());
      toast.info("Impersonation session ended — you're back in your own admin session.");
      navigate("/platform", { replace: true });
    }
  }, [impersonationSessionExpired, dispatch, navigate]);

  // The page says why (SignedInDevicesPage). Not twice: whatever is asked for on that page is refused as well.
  useEffect(() => {
    if (secondStepRequired) {
      dispatch(clearSecondStepRequired());
      if (location.pathname !== TWO_STEP_PATH) navigate(TWO_STEP_PATH, { replace: true });
    }
  }, [secondStepRequired, location, dispatch, navigate]);

  return (
    <>
      <ImpersonationBanner />
      <Outlet />
    </>
  );
}

function AppLayout() {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  // See getRoleRedirectPath's doc comment — an impersonating admin gets the owner shell,
  // not the platform admin console, so its nav actually points at studio-scoped pages.
  if (role === Role.Admin && impersonating) return <OwnerLayout />;
  switch (role) {
    case Role.Owner:  return <OwnerLayout />;
    case Role.Artist: return <ArtistLayout />;
    case Role.Client: return <ClientLayout />;
    case Role.Admin: return <AdminLayout />;
    default:          return <Outlet />;
  }
}

export const routes: RouteObject[] = [
  // The account pages: public, outside every themed layout, and ink like Home, dark on every device (/register since
  // 20 Dec 2026, the others since ACCOUNT-PAGES, 23 Dec 2026).
  { path: "/login",           ...lazyPage(() => import("@/features/auth/components/LoginPage"), "LoginPage", inInk) },
  { path: "/forgot-password", ...lazyPage(() => import("@/features/auth/components/ForgotPasswordPage"), "ForgotPasswordPage", inInk) },
  { path: "/reset-password",  ...lazyPage(() => import("@/features/auth/components/ResetPasswordPage"), "ResetPasswordPage", inInk) },
  { path: "/verify-email",    ...lazyPage(() => import("@/features/auth/components/VerifyEmailPage"), "VerifyEmailPage", inInk) },
  { path: "/confirm-change-email", ...lazyPage(() => import("@/features/auth/components/ConfirmChangeEmailPage"), "ConfirmChangeEmailPage", inInk) },
  { path: "/register",         ...lazyPage(() => import("@/features/studios/components/RegisterStudioPage"), "RegisterStudioPage", inInk) },
  { path: "/client-register", ...lazyPage(() => import("@/features/auth/components/ClientRegisterPage"), "ClientRegisterPage", inInk) },
  { path: "/map",             ...lazyPage(() => import("@/features/map/components/StudioMapPage"), "StudioMapPage") },
  // FU8: brand accents (data-theme="public") for the public pages outside PublicContentLayout.
  { path: "/discover",        ...lazyPage(loadDiscover, "DiscoverPage", inInk) },
  { path: "/s/:slug",                 ...lazyPage(() => import("@/features/public/components/StudioPortfolioPage"), "StudioPortfolioPage", inInk) },
  { path: "/artist/:slug",            ...lazyPage(() => import("@/features/public/components/ArtistPortfolioPage"), "ArtistPortfolioPage", inInk) },
  { path: "/share/:token",            ...lazyPage(() => import("@/features/public/components/SharedDesignPage"), "SharedDesignPage") },
  { path: "/embed/:studioSlug",       ...lazyPage(() => import("@/features/public/components/EmbedPage"), "EmbedPage") },
  { path: "/s/:slug/gift-cards/buy",  ...lazyPage(() => import("@/features/gift-cards/components/PurchaseGiftCardPage"), "PurchaseGiftCardPage") },

  // ── Public policy / legal surfaces (PENA-101, PENA-102) ─────────────────────
  // Top-level, outside the authenticated AppRoot tree. Before these existed,
  // CatchAllRedirect silently bounced /privacy and /terms to /discover.
  { path: "/privacy",         ...lazyPage(() => import("@/features/public/components/PrivacyPolicyPage"), "PrivacyPolicyPage") },
  { path: "/terms",           ...lazyPage(() => import("@/features/public/components/TermsOfServicePage"), "TermsOfServicePage") },
  { path: "/client-terms",    ...lazyPage(() => import("@/features/public/components/ClientTermsPage"), "ClientTermsPage") },
  { path: "/refund-policy",   ...lazyPage(() => import("@/features/public/components/RefundPolicyPage"), "RefundPolicyPage") },
  { path: "/contact",         ...lazyPage(() => import("@/features/public/components/ContactPage"), "ContactPage") },
  { path: "/features",        ...lazyPage(() => import("@/features/public/components/FeaturesPage"), "FeaturesPage") },
  { path: "/pricing",         ...lazyPage(() => import("@/features/public/components/PricingPage"), "PricingPage") },
  { path: "/use/booking",     ...lazyPage(() => import("@/features/public/components/UseCaseBookingPage"), "UseCaseBookingPage") },
  { path: "/use/deposits",    ...lazyPage(() => import("@/features/public/components/UseCaseDepositsPage"), "UseCaseDepositsPage") },
  { path: "/use/consent-forms", ...lazyPage(() => import("@/features/public/components/UseCaseConsentFormsPage"), "UseCaseConsentFormsPage") },
  { path: "/faq",             ...lazyPage(() => import("@/features/public/components/FaqPage"), "FaqPage") },
  { path: "/unsubscribe",     ...lazyPage(() => import("@/features/public/components/UnsubscribePage"), "UnsubscribePage") },
  // OPT2: the signed email-preferences link in reminder and campaign emails. No sign-in: the token is the key.
  { path: "/email-preferences", ...lazyPage(() => import("@/features/public/components/EmailPreferencesPage"), "EmailPreferencesPage", inPublicTheme) },
  // Status page Meta links to after its Instagram Data Deletion callback (App Review requirement).
  { path: "/data-deletion/instagram", ...lazyPage(() => import("@/features/public/components/InstagramDataDeletionPage"), "InstagramDataDeletionPage") },
  // Where POK's hosted payment page returns the payer (G-12) — public: the payer may not be signed in.
  { path: "/payment-result", ...lazyPage(() => import("@/features/payments/components/PaymentResultPage"), "PaymentResultPage", inPublicTheme) },

  {
    path: "/",
    element: <AppRoot />,
    children: [
      { index: true, element: <IndexRedirect /> },
      // /book is reachable unauthenticated (guest checkout, Decision #1) — sits outside the
      // blanket auth RoleGuard below, but still gets AppLayout for an authenticated visit
      // (AppLayout itself already falls back to a bare Outlet with no role, matching the
      // guest page's own self-contained PublicPageHeader shell). BookPage internally
      // preserves the pre-existing Client/Admin-only restriction for authenticated users.
      {
        element: <AppLayout />,
        children: [
          { path: "book", ...lazyPage(() => import("@/features/appointments/components/BookPage"), "BookPage", inWriteGuard) },
          // C09: the waitlist email's link. Public like /book (a guest has no account); the claim token
          // is in the URL fragment, never the path, so no server ever logs it.
          { path: "waitlist/claim", ...lazyPage(() => import("@/features/waitlist/components/WaitlistClaimPage"), "WaitlistClaimPage") },
          // C05: the "booking attempt" email's link. Public so a signed-out visitor sees why to sign in; the
          // resume token is in the URL fragment (never sent to a server) and the claim itself needs a client sign-in.
          { path: "booking-drafts/resume", ...lazyPage(() => import("@/features/appointments/components/BookingDraftResumePage"), "BookingDraftResumePage") },
        ],
      },
      {
        element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
        children: [
          {
            element: <AppLayout />,
            children: [
              // ── Client ──────────────────────────────────────────────────────
              {
                path: "my-studios",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/auth/components/MyStudiosPage"), "MyStudiosPage") }],
              },
              // The client's own appointment page (DEC02) — deep-linkable; a signed-out visitor comes
              // back here after sign-in. Staff keep /appointments/:id, which is unchanged.
              {
                path: "my-appointments",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [
                  // The client's home (C01): their bookings, with booking one action away.
                  { index: true, ...lazyPage(() => import("@/features/appointments/components/MyBookingsPage"), "MyBookingsPage") },
                  { path: ":id", ...lazyPage(() => import("@/features/appointments/components/ClientAppointmentDetailPage"), "ClientAppointmentDetailPage") },
                ],
              },

              // ── Artist + Owner ───────────────────────────────────────────────
              // The viewer's own assigned sessions today (E04a). An owner who is also an artist sees
              // their own work here; the studio-wide view is the schedule and the dashboard.
              {
                path: "today",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/today/components/TodayPage"), "TodayPage") }],
              },
              {
                path: "schedule",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/appointments/components/SchedulePage"), "SchedulePage") },
                  // E04c (A06): the viewer's own working hours and time off, next to the schedule.
                  { path: "availability", ...lazyPage(() => import("@/features/artists/components/AvailabilityPage"), "AvailabilityPage") },
                ],
              },

              // ── Owner ───────────────────────────────────────────────────────
              {
                path: "dashboard",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/dashboard/components/DashboardPage"), "DashboardPage") }],
              },

              // ── Admin platform ─────────────────────────────────────────────
              {
                path: "platform",
                element: <RoleGuard allowedRoles={[Role.Admin]} />,
                children: [
                  { index: true,               ...lazyPage(() => import("@/features/platform/components/AdminDashboardPage"), "AdminDashboardPage") },
                  { path: "traffic",           ...lazyPage(() => import("@/features/platform/components/LiveTrafficPage"), "LiveTrafficPage") },
                  { path: "health",            ...lazyPage(() => import("@/features/platform/components/PlatformHealthPage"), "PlatformHealthPage") },
                  { path: "studios",           ...lazyPage(() => import("@/features/platform/components/AdminStudioListPage"), "AdminStudioListPage") },
                  { path: "studios/:studioId", ...lazyPage(() => import("@/features/platform/components/AdminStudioDetailPage"), "AdminStudioDetailPage") },
                  {
                    path: "plans",
                    children: [
                      { index: true,        ...lazyPage(() => import("@/features/platform/components/PlanManagementPage"), "PlanManagementPage") },
                      { path: "new",        ...lazyPage(() => import("@/features/platform/components/PlanEditPage"), "PlanEditPage") },
                      { path: ":planId/edit", ...lazyPage(() => import("@/features/platform/components/PlanEditPage"), "PlanEditPage") },
                    ],
                  },
                  { path: "subscriptions",     ...lazyPage(() => import("@/features/platform/components/SubscriptionOversightPage"), "SubscriptionOversightPage") },
                  { path: "launch-offer-step-ups", ...lazyPage(() => import("@/features/platform/components/LaunchOfferStepUpsPage"), "LaunchOfferStepUpsPage") },
                  { path: "invoices",          ...lazyPage(() => import("@/features/platform/components/InvoicesToIssuePage"), "InvoicesToIssuePage") },
                  { path: "referrals",         ...lazyPage(() => import("@/features/platform/components/PlatformReferralPage"), "PlatformReferralPage") },
                  { path: "reports",           ...lazyPage(() => import("@/features/platform/components/IndustryReportsPage"), "IndustryReportsPage") },
                  { path: "feedback",          ...lazyPage(() => import("@/features/feedback/components/FeedbackInboxPage"), "FeedbackInboxPage") },
                  { path: "support-figures",   ...lazyPage(() => import("@/features/platform/components/SupportFiguresPage"), "SupportFiguresPage") },
                  { path: "help-insights",     ...lazyPage(() => import("@/features/platform/components/HelpInsightsPage"), "HelpInsightsPage") },
                  { path: "policy-notices",    ...lazyPage(() => import("@/features/platform/components/PolicyNoticesPage"), "PolicyNoticesPage") },
                  { path: "audit-log",         ...lazyPage(() => import("@/features/platform/components/AuditLogPage"), "AuditLogPage") },
                  { path: "conduct-reports",   ...lazyPage(() => import("@/features/conduct-reports/components/ConductReportInboxPage"), "ConductReportInboxPage") },
                ],
              },

              // ── Shared: appointments ────────────────────────────────────────
              {
                path: "appointments",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { path: "new", ...lazyPage(() => import("@/features/appointments/components/StaffBookAppointmentPage"), "StaffBookAppointmentPage", inWriteGuard) },
                  { path: ":id", ...lazyPage(() => import("@/features/appointments/components/AppointmentDetailPage"), "AppointmentDetailPage") },
                ],
              },

              // ── Shared: artists ─────────────────────────────────────────────
              {
                path: "artists",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/artists/components/ArtistListPage"), "ArtistListPage") },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/artists/components/CreateArtistPage"), "CreateArtistPage", inWriteGuard) }],
                  },
                  { path: ":id", ...lazyPage(() => import("@/features/artists/components/ArtistDetailPage"), "ArtistDetailPage") },
                ],
              },

              // ── Client: self-profile ────────────────────────────────────────
              {
                path: "clients/me",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/clients/components/MyProfilePage"), "MyProfilePage") }],
              },

              // ── Client: saved payment methods ───────────────────────────────
              {
                path: "clients/me/payment-methods",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/saved-payment-methods/components/SavedPaymentMethodsPage"), "SavedPaymentMethodsPage") }],
              },

              // ── Shared: clients ─────────────────────────────────────────────
              {
                path: "clients",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,                   ...lazyPage(() => import("@/features/clients/components/ClientListPage"), "ClientListPage") },
                  { path: "new",                   ...lazyPage(() => import("@/features/clients/components/CreateClientPage"), "CreateClientPage", inWriteGuard) },
                  { path: ":id",                   ...lazyPage(() => import("@/features/clients/components/ClientDetailPage"), "ClientDetailPage") },
                  { path: ":id/tattoos/:tattooId", ...lazyPage(() => import("@/features/clients/components/TattooRecordDetailPage"), "TattooRecordDetailPage") },
                ],
              },

              // ── Shared: designs ─────────────────────────────────────────────
              {
                path: "designs",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/designs/components/DesignListPage"), "DesignListPage") },
                  {
                    element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { path: "new",        ...lazyPage(() => import("@/features/designs/components/CreateDesignPage"), "CreateDesignPage", inWriteGuard) },
                      { path: ":id/upload", ...lazyPage(() => import("@/features/designs/components/UploadRevisionPage"), "UploadRevisionPage", inWriteGuard) },
                    ],
                  },
                  { path: ":id", ...lazyPage(() => import("@/features/designs/components/DesignDetailPage"), "DesignDetailPage") },
                ],
              },

              // ── Shared: services ─────────────────────────────────────────────
              {
                path: "services",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/services/components/ServiceListPage"), "ServiceListPage") },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/services/components/CreateServicePage"), "CreateServicePage", inWriteGuard) }],
                  },
                  { path: ":id", ...lazyPage(() => import("@/features/services/components/ServiceDetailPage"), "ServiceDetailPage") },
                ],
              },

              // ── Shared: deposit rules ───────────────────────────────────────
              {
                path: "deposit-rules",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/deposit-rules/components/DepositRuleListPage"), "DepositRuleListPage") },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/deposit-rules/components/CreateDepositRulePage"), "CreateDepositRulePage", inWriteGuard) }],
                  },
                  { path: ":id", ...lazyPage(() => import("@/features/deposit-rules/components/DepositRuleDetailPage"), "DepositRuleDetailPage") },
                ],
              },

              // ── Shared: waitlist ─────────────────────────────────────────────
              {
                path: "waitlist",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/waitlist/components/WaitlistQueuePage"), "WaitlistQueuePage") },
                ],
              },
              {
                path: "waitlist/mine",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/waitlist/components/MyWaitlistPage"), "MyWaitlistPage") },
                ],
              },

              // ── Owner: booth rent ────────────────────────────────────────────
              {
                path: "booth-rent",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/booth-rent/components/BoothRentManagementPage"), "BoothRentManagementPage") },
                ],
              },

              // ── Owner: gift cards ────────────────────────────────────────────
              {
                path: "gift-cards",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/gift-cards/components/GiftCardListPage"), "GiftCardListPage") },
                ],
              },

              // ── Shared: packages ─────────────────────────────────────────────
              {
                path: "packages",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Owner, Role.Admin]} />,
                children: [
                  {
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/session-packages/components/PackageListPage"), "PackageListPage") }],
                  },
                  {
                    path: "buy",
                    element: <RoleGuard allowedRoles={[Role.Client]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/session-packages/components/PurchasePackagePage"), "PurchasePackagePage") }],
                  },
                ],
              },

              // ── Owner: intake form builder ───────────────────────────────────
              {
                path: "intake-form-builder",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/forms/components/IntakeFormBuilderPage"), "IntakeFormBuilderPage", inWriteGuard) }],
              },

              // ── Owner: promo codes ──────────────────────────────────────────
              {
                path: "promo-codes",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/promo-codes/components/PromoCodeListPage"), "PromoCodeListPage") },
                  { path: "new", ...lazyPage(() => import("@/features/promo-codes/components/CreatePromoCodePage"), "CreatePromoCodePage") },
                  { path: ":id", ...lazyPage(() => import("@/features/promo-codes/components/PromoCodeDetailPage"), "PromoCodeDetailPage") },
                ],
              },

              // ── Shared: forms ────────────────────────────────────────────────
              {
                path: "forms",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  {
                    path: "intake/new",
                    element: <RoleGuard allowedRoles={[Role.Client]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/forms/components/SubmitIntakeFormPage"), "SubmitIntakeFormPage") }],
                  },
                  {
                    path: "intake",
                    element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { index: true, ...lazyPage(() => import("@/features/forms/components/IntakeFormListPage"), "IntakeFormListPage") },
                      { path: ":id", ...lazyPage(() => import("@/features/forms/components/IntakeFormDetailPage"), "IntakeFormDetailPage") },
                    ],
                  },
                  {
                    path: "consent/new",
                    element: <RoleGuard allowedRoles={[Role.Client]} />,
                    children: [{ index: true, ...lazyPage(() => import("@/features/forms/components/SignConsentFormPage"), "SignConsentFormPage") }],
                  },
                  {
                    path: "consent",
                    element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { index: true, ...lazyPage(() => import("@/features/forms/components/ConsentFormListPage"), "ConsentFormListPage") },
                      { path: ":id", ...lazyPage(() => import("@/features/forms/components/ConsentFormDetailPage"), "ConsentFormDetailPage") },
                    ],
                  },
                ],
              },

              // ── Shared: notifications ───────────────────────────────────────
              {
                path: "notifications",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/notifications/components/NotificationLogListPage"), "NotificationLogListPage") },
                ],
              },

              // ── Owner: billing ──────────────────────────────────────────────
              {
                path: "billing",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,       ...lazyPage(() => import("@/features/billing/components/BillingPage"), "BillingPage") },
                  { path: "subscribe", ...lazyPage(() => import("@/features/billing/components/SubscribePage"), "SubscribePage") },
                  // W1 S2: POK sends the owner back here after its secure payment page.
                  { path: "pok-return", ...lazyPage(() => import("@/features/billing/components/PokReturnPage"), "PokReturnPage") },
                ],
              },

              // ── Owner: studio profile ───────────────────────────────────────
              {
                path: "studios",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { path: "me", ...lazyPage(() => import("@/features/studios/components/StudioProfilePage"), "StudioProfilePage") },
                ],
              },

              // ── Owner: reports ───────────────────────────────────────────────
              {
                path: "reports",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/reports/components/ReportsPage"), "ReportsPage") },
                ],
              },

              // ── Owner: marketing campaigns ──────────────────────────────────
              {
                path: "campaigns",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/campaigns/components/CampaignsPage"), "CampaignsPage") },
                ],
              },

              // ── Artist (+ owner-as-artist): my earnings ─────────────────────
              {
                path: "earnings",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/reports/components/MyEarningsPage"), "MyEarningsPage") },
                ],
              },

              // ── Owner + Artist: conduct reports ─────────────────────────────
              {
                path: "conduct-reports",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/conduct-reports/components/ConductReportsPage"), "ConductReportsPage") },
                ],
              },

              // ── Owner: support requests sent to the studio (SUPPORT-ASSISTANT 17.2) ──
              {
                path: "support-requests",
                element: <RoleGuard allowedRoles={[Role.Owner]} />,
                children: [
                  { index: true, ...lazyPage(() => import("@/features/feedback/components/StudioSupportRequestsPage"), "StudioSupportRequestsPage") },
                ],
              },

              // ── Shared: in-app messaging (client, artist, owner — not admin, see
              // messaging Decision 1) ─────────────────────────────────────────
              {
                path: "messages",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/messaging/components/MessagesInboxPage"), "MessagesInboxPage") }],
              },

              // ── Owner: payments ─────────────────────────────────────────────
              {
                path: "payments",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,            ...lazyPage(() => import("@/features/payments/components/PaymentListPage"), "PaymentListPage") },
                  { path: "new",            ...lazyPage(() => import("@/features/payments/components/CreatePaymentIntentPage"), "CreatePaymentIntentPage") },
                  { path: ":appointmentId", ...lazyPage(() => import("@/features/payments/components/PaymentDetailPage"), "PaymentDetailPage") },
                ],
              },

              // ── Client: deposit checkout ────────────────────────────────────
              {
                path: "pay/:paymentId",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Owner, Role.Artist, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/payments/components/DepositCheckoutPage"), "DepositCheckoutPage") }],
              },

              // ── Auth: account settings ───────────────────────────────────────
              {
                path: "account/change-password",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/auth/components/ChangePasswordPage"), "ChangePasswordPage") }],
              },
              {
                path: "account/devices",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/auth/components/SignedInDevicesPage"), "SignedInDevicesPage") }],
              },
              {
                path: "account/change-email",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, ...lazyPage(() => import("@/features/auth/components/RequestChangeEmailPage"), "RequestChangeEmailPage") }],
              },
            ],
          },
        ],
      },
    ],
  },
  { path: "*", element: <NotFoundRoute /> },
];

// S03: a record opened from far down a list used to open its detail page scrolled to the same depth, and
// going back lost the list position. ScrollRestoration starts each new page at the top and puts a page you
// return to (browser back) where you left it. It needs a data router, so it wraps the real router only;
// tests mount `routes` and AppRoot directly.
//
// React Router remembers a position under the location's key, and the first page of every visit has the same key,
// "default". So a page opened by its address took over the depth of the one opened that way before it in the same tab
// (Home after Pricing, 25 Dec 2026). The path beside "default" keeps them apart. Every later page has a key of its own.
export function scrollKey(location: { key: string; pathname: string }): string {
  return location.key === "default" ? `default:${location.pathname}` : location.key;
}

function RouterRoot() {
  const role = useAppSelector((s) => s.auth.role);
  const knownRole = useRef<Role | null>(role);
  // Acceptable useEffect: a browser side effect. Only when someone signs in, not for a tab opened signed in.
  useEffect(() => {
    if (role && !knownRole.current) prefetchPage(ROLE_HOME_PAGES[role]);
    knownRole.current = role;
  }, [role]);

  return (
    <>
      <ScrollRestoration getKey={scrollKey} />
      <NavigationProgress />
      <Outlet />
      <PublicAssistant />
    </>
  );
}

export const router = createBrowserRouter([
  { element: <RouterRoot />, errorElement: <RouteError />, hydrateFallbackElement: <PageFallback />, children: routes },
]);
