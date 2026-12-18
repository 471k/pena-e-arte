import { useEffect } from "react";
import { Navigate, Outlet, ScrollRestoration, createBrowserRouter, useLocation, useNavigate } from "react-router-dom";
import type { Location } from "react-router-dom";
import { LoginPage, ForgotPasswordPage, ResetPasswordPage, ChangePasswordPage, SignedInDevicesPage, RequestChangeEmailPage, ConfirmChangeEmailPage, VerifyEmailPage, ClientRegisterPage, MyStudiosPage } from "@/features/auth";
import { RegisterStudioPage, StudioProfilePage } from "@/features/studios";
import { BillingPage, PokReturnPage, SubscribePage } from "@/features/billing";
import { DashboardPage } from "@/features/dashboard";
import { StudioMapPage } from "@/features/map";
import { SchedulePage, BookPage, AppointmentDetailPage, ClientAppointmentDetailPage, MyBookingsPage, BookingDraftResumePage } from "@/features/appointments";
import { TodayPage } from "@/features/today";
import { ArtistListPage, ArtistDetailPage, CreateArtistPage, AvailabilityPage } from "@/features/artists";
import { ClientListPage, CreateClientPage, ClientDetailPage, MyProfilePage, TattooRecordDetailPage } from "@/features/clients";
import { DesignListPage, CreateDesignPage, UploadRevisionPage, DesignDetailPage } from "@/features/designs";
import {
  SubmitIntakeFormPage,
  IntakeFormListPage,
  IntakeFormBuilderPage,
  IntakeFormDetailPage,
  SignConsentFormPage,
  ConsentFormListPage,
  ConsentFormDetailPage,
} from "@/features/forms";
import { DepositRuleListPage, DepositRuleDetailPage, CreateDepositRulePage } from "@/features/deposit-rules";
import { ServiceListPage, ServiceDetailPage, CreateServicePage } from "@/features/services";
import { SavedPaymentMethodsPage } from "@/features/saved-payment-methods";
import { PromoCodeListPage, PromoCodeDetailPage, CreatePromoCodePage } from "@/features/promo-codes";
import { ReportsPage, MyEarningsPage } from "@/features/reports";
import { NotificationLogListPage } from "@/features/notifications";
import { PaymentListPage, PaymentDetailPage, CreatePaymentIntentPage, DepositCheckoutPage, PaymentResultPage } from "@/features/payments";
import {
  AdminDashboardPage,
  AdminStudioListPage,
  AdminStudioDetailPage,
  PlanManagementPage,
  PlanEditPage,
  SubscriptionOversightPage,
  LaunchOfferStepUpsPage,
  InvoicesToIssuePage,
  PlatformReferralPage,
  IndustryReportsPage,
  HelpInsightsPage,
  AuditLogPage,
  LiveTrafficPage,
  PlatformHealthPage,
} from "@/features/platform";
import { FeedbackInboxPage } from "@/features/feedback";
import { PublicThemeScope, StudioPortfolioPage, ArtistPortfolioPage, SharedDesignPage, EmbedPage, DiscoverPage, HomePage, PrivacyPolicyPage, TermsOfServicePage, ClientTermsPage, RefundPolicyPage, ContactPage, UnsubscribePage, EmailPreferencesPage, InstagramDataDeletionPage, NotFoundPage, FeaturesPage, PricingPage, UseCaseBookingPage, UseCaseDepositsPage, UseCaseConsentFormsPage, FaqPage } from "@/features/public";
import { ConductReportsPage, ConductReportInboxPage } from "@/features/conduct-reports";
import { MessagesInboxPage } from "@/features/messaging";
import { WaitlistQueuePage, MyWaitlistPage, WaitlistClaimPage } from "@/features/waitlist";
import { BoothRentManagementPage } from "@/features/booth-rent";
import { GiftCardListPage, PurchaseGiftCardPage } from "@/features/gift-cards";
import { PackageListPage, PurchasePackagePage } from "@/features/session-packages";
import { CampaignsPage } from "@/features/campaigns";
import { ErrorBoundary } from "@/shared/components/ErrorBoundary";
import { SupportViewWriteGuard } from "@/shared/components/SupportViewWriteGuard";
import { SUPPORT_VIEW_HOME } from "@/shared/hooks/useSupportView";
import { ImpersonationBanner } from "@/shared/components/ImpersonationBanner";
import { ClientLayout } from "@/layouts/ClientLayout";
import { ArtistLayout } from "@/layouts/ArtistLayout";
import { OwnerLayout } from "@/layouts/OwnerLayout";
import { AdminLayout } from "@/layouts/AdminLayout";
import { Role } from "@/shared/types/roles";
import { logout } from "@/features/auth/authSlice";
import { clearSessionExpired, clearImpersonationSessionExpired } from "@/features/ui/uiSlice";
import { useAppDispatch, useAppSelector } from "./hooks";
import { toast } from "sonner";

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

export function RoleGuard({ allowedRoles }: { allowedRoles: Role[] }) {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  const location = useLocation();

  if (!role) return <Navigate to={loginPathFor(location)} replace />;
  if (!allowedRoles.includes(role)) return <Navigate to={getRoleRedirectPath(role, impersonating)} replace />;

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

function IndexRedirect() {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  // Unauthenticated root visit now lands on the public Home surface (PENA-102)
  // instead of being bounced straight into /discover. Authenticated users still
  // go to their role home.
  if (!role) return <HomePage />;
  return <Navigate to={getRoleRedirectPath(role, impersonating)} replace />;
}

// Any URL no route matches gets a real "Page not found" instead of a silent redirect, so a broken
// link is visible and the user chooses where to go next.
function NotFoundRoute() {
  const role = useAppSelector((s) => s.auth.role);
  const impersonating = useAppSelector((s) => s.auth.impersonation !== null);
  if (!role) return <PublicThemeScope><NotFoundPage homePath="/" homeLabel="Go to the home page" showDiscover /></PublicThemeScope>;
  return <NotFoundPage homePath={getRoleRedirectPath(role, impersonating)} homeLabel="Back to TattooOS" />;
}

export function AppRoot() {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const location = useLocation();
  const sessionExpired = useAppSelector((s) => s.ui.sessionExpired);
  const impersonationSessionExpired = useAppSelector((s) => s.ui.impersonationSessionExpired);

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

export const routes = [
  // Sign-in, client sign-up and the payment return page are public pages outside every themed layout. They
  // carry the brand accents through the same scope as the other public pages (FU8), so their buttons and links
  // are the brand violet through tokens, not raw violet classes (7 Dec 2026).
  { path: "/login",           element: <PublicThemeScope><LoginPage /></PublicThemeScope> },
  { path: "/forgot-password", element: <ForgotPasswordPage /> },
  { path: "/reset-password",  element: <ResetPasswordPage /> },
  { path: "/verify-email",    element: <VerifyEmailPage /> },
  { path: "/confirm-change-email", element: <ConfirmChangeEmailPage /> },
  { path: "/register",         element: <RegisterStudioPage /> },
  { path: "/client-register", element: <PublicThemeScope><ClientRegisterPage /></PublicThemeScope> },
  { path: "/map",             element: <StudioMapPage /> },
  // FU8: brand accents (data-theme="public") for the public pages outside PublicContentLayout.
  { path: "/discover",        element: <PublicThemeScope theme="public-ink"><DiscoverPage /></PublicThemeScope> },
  { path: "/s/:slug",                 element: <PublicThemeScope><StudioPortfolioPage /></PublicThemeScope> },
  { path: "/artist/:slug",            element: <PublicThemeScope><ArtistPortfolioPage /></PublicThemeScope> },
  { path: "/share/:token",            element: <SharedDesignPage /> },
  { path: "/embed/:studioSlug",       element: <EmbedPage /> },
  { path: "/s/:slug/gift-cards/buy",  element: <PurchaseGiftCardPage /> },

  // ── Public policy / legal surfaces (PENA-101, PENA-102) ─────────────────────
  // Top-level, outside the authenticated AppRoot tree. Before these existed,
  // CatchAllRedirect silently bounced /privacy and /terms to /discover.
  { path: "/privacy",         element: <PrivacyPolicyPage /> },
  { path: "/terms",           element: <TermsOfServicePage /> },
  { path: "/client-terms",    element: <ClientTermsPage /> },
  { path: "/refund-policy",   element: <RefundPolicyPage /> },
  { path: "/contact",         element: <ContactPage /> },
  { path: "/features",        element: <FeaturesPage /> },
  { path: "/pricing",         element: <PricingPage /> },
  { path: "/use/booking",     element: <UseCaseBookingPage /> },
  { path: "/use/deposits",    element: <UseCaseDepositsPage /> },
  { path: "/use/consent-forms", element: <UseCaseConsentFormsPage /> },
  { path: "/faq",             element: <FaqPage /> },
  { path: "/unsubscribe",     element: <UnsubscribePage /> },
  // OPT2: the signed email-preferences link in reminder and campaign emails. No sign-in: the token is the key.
  { path: "/email-preferences", element: <PublicThemeScope><EmailPreferencesPage /></PublicThemeScope> },
  // Status page Meta links to after its Instagram Data Deletion callback (App Review requirement).
  { path: "/data-deletion/instagram", element: <InstagramDataDeletionPage /> },
  // Where POK's hosted payment page returns the payer (G-12) — public: the payer may not be signed in.
  { path: "/payment-result", element: <PublicThemeScope><PaymentResultPage /></PublicThemeScope> },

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
          { path: "book", element: <ErrorBoundary><SupportViewWriteGuard><BookPage /></SupportViewWriteGuard></ErrorBoundary> },
          // C09: the waitlist email's link. Public like /book (a guest has no account); the claim token
          // is in the URL fragment, never the path, so no server ever logs it.
          { path: "waitlist/claim", element: <ErrorBoundary><WaitlistClaimPage /></ErrorBoundary> },
          // C05: the "booking attempt" email's link. Public so a signed-out visitor sees why to sign in; the
          // resume token is in the URL fragment (never sent to a server) and the claim itself needs a client sign-in.
          { path: "booking-drafts/resume", element: <ErrorBoundary><BookingDraftResumePage /></ErrorBoundary> },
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
                children: [{ index: true, element: <ErrorBoundary><MyStudiosPage /></ErrorBoundary> }],
              },
              // The client's own appointment page (DEC02) — deep-linkable; a signed-out visitor comes
              // back here after sign-in. Staff keep /appointments/:id, which is unchanged.
              {
                path: "my-appointments",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [
                  // The client's home (C01): their bookings, with booking one action away.
                  { index: true, element: <ErrorBoundary><MyBookingsPage /></ErrorBoundary> },
                  { path: ":id", element: <ErrorBoundary><ClientAppointmentDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Artist + Owner ───────────────────────────────────────────────
              // The viewer's own assigned sessions today (E04a). An owner who is also an artist sees
              // their own work here; the studio-wide view is the schedule and the dashboard.
              {
                path: "today",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><TodayPage /></ErrorBoundary> }],
              },
              {
                path: "schedule",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><SchedulePage /></ErrorBoundary> },
                  // E04c (A06): the viewer's own working hours and time off, next to the schedule.
                  { path: "availability", element: <ErrorBoundary><AvailabilityPage /></ErrorBoundary> },
                ],
              },

              // ── Owner ───────────────────────────────────────────────────────
              {
                path: "dashboard",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><DashboardPage /></ErrorBoundary> }],
              },

              // ── Admin platform ─────────────────────────────────────────────
              {
                path: "platform",
                element: <RoleGuard allowedRoles={[Role.Admin]} />,
                children: [
                  { index: true,               element: <ErrorBoundary><AdminDashboardPage /></ErrorBoundary> },
                  { path: "traffic",           element: <ErrorBoundary><LiveTrafficPage /></ErrorBoundary> },
                  { path: "health",            element: <ErrorBoundary><PlatformHealthPage /></ErrorBoundary> },
                  { path: "studios",           element: <ErrorBoundary><AdminStudioListPage /></ErrorBoundary> },
                  { path: "studios/:studioId", element: <ErrorBoundary><AdminStudioDetailPage /></ErrorBoundary> },
                  {
                    path: "plans",
                    children: [
                      { index: true,        element: <ErrorBoundary><PlanManagementPage /></ErrorBoundary> },
                      { path: "new",        element: <ErrorBoundary><PlanEditPage /></ErrorBoundary> },
                      { path: ":planId/edit", element: <ErrorBoundary><PlanEditPage /></ErrorBoundary> },
                    ],
                  },
                  { path: "subscriptions",     element: <ErrorBoundary><SubscriptionOversightPage /></ErrorBoundary> },
                  { path: "launch-offer-step-ups", element: <ErrorBoundary><LaunchOfferStepUpsPage /></ErrorBoundary> },
                  { path: "invoices",          element: <ErrorBoundary><InvoicesToIssuePage /></ErrorBoundary> },
                  { path: "referrals",         element: <ErrorBoundary><PlatformReferralPage /></ErrorBoundary> },
                  { path: "reports",           element: <ErrorBoundary><IndustryReportsPage /></ErrorBoundary> },
                  { path: "feedback",          element: <ErrorBoundary><FeedbackInboxPage /></ErrorBoundary> },
                  { path: "help-insights",     element: <ErrorBoundary><HelpInsightsPage /></ErrorBoundary> },
                  { path: "audit-log",         element: <ErrorBoundary><AuditLogPage /></ErrorBoundary> },
                  { path: "conduct-reports",   element: <ErrorBoundary><ConductReportInboxPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: appointments ────────────────────────────────────────
              {
                path: "appointments",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { path: ":id", element: <ErrorBoundary><AppointmentDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: artists ─────────────────────────────────────────────
              {
                path: "artists",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><ArtistListPage /></ErrorBoundary> },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, element: <ErrorBoundary><SupportViewWriteGuard><CreateArtistPage /></SupportViewWriteGuard></ErrorBoundary> }],
                  },
                  { path: ":id", element: <ErrorBoundary><ArtistDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Client: self-profile ────────────────────────────────────────
              {
                path: "clients/me",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><MyProfilePage /></ErrorBoundary> }],
              },

              // ── Client: saved payment methods ───────────────────────────────
              {
                path: "clients/me/payment-methods",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [{ index: true, element: <ErrorBoundary><SavedPaymentMethodsPage /></ErrorBoundary> }],
              },

              // ── Shared: clients ─────────────────────────────────────────────
              {
                path: "clients",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,                   element: <ErrorBoundary><ClientListPage /></ErrorBoundary> },
                  { path: "new",                   element: <ErrorBoundary><SupportViewWriteGuard><CreateClientPage /></SupportViewWriteGuard></ErrorBoundary> },
                  { path: ":id",                   element: <ErrorBoundary><ClientDetailPage /></ErrorBoundary> },
                  { path: ":id/tattoos/:tattooId", element: <ErrorBoundary><TattooRecordDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: designs ─────────────────────────────────────────────
              {
                path: "designs",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><DesignListPage /></ErrorBoundary> },
                  {
                    element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { path: "new",        element: <ErrorBoundary><SupportViewWriteGuard><CreateDesignPage /></SupportViewWriteGuard></ErrorBoundary> },
                      { path: ":id/upload", element: <ErrorBoundary><SupportViewWriteGuard><UploadRevisionPage /></SupportViewWriteGuard></ErrorBoundary> },
                    ],
                  },
                  { path: ":id", element: <ErrorBoundary><DesignDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: services ─────────────────────────────────────────────
              {
                path: "services",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><ServiceListPage /></ErrorBoundary> },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, element: <ErrorBoundary><SupportViewWriteGuard><CreateServicePage /></SupportViewWriteGuard></ErrorBoundary> }],
                  },
                  { path: ":id", element: <ErrorBoundary><ServiceDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: deposit rules ───────────────────────────────────────
              {
                path: "deposit-rules",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><DepositRuleListPage /></ErrorBoundary> },
                  {
                    path: "new",
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, element: <ErrorBoundary><SupportViewWriteGuard><CreateDepositRulePage /></SupportViewWriteGuard></ErrorBoundary> }],
                  },
                  { path: ":id", element: <ErrorBoundary><DepositRuleDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: waitlist ─────────────────────────────────────────────
              {
                path: "waitlist",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><WaitlistQueuePage /></ErrorBoundary> },
                ],
              },
              {
                path: "waitlist/mine",
                element: <RoleGuard allowedRoles={[Role.Client]} />,
                children: [
                  { index: true, element: <ErrorBoundary><MyWaitlistPage /></ErrorBoundary> },
                ],
              },

              // ── Owner: booth rent ────────────────────────────────────────────
              {
                path: "booth-rent",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><BoothRentManagementPage /></ErrorBoundary> },
                ],
              },

              // ── Owner: gift cards ────────────────────────────────────────────
              {
                path: "gift-cards",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><GiftCardListPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: packages ─────────────────────────────────────────────
              {
                path: "packages",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Owner, Role.Admin]} />,
                children: [
                  {
                    element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                    children: [{ index: true, element: <ErrorBoundary><PackageListPage /></ErrorBoundary> }],
                  },
                  {
                    path: "buy",
                    element: <RoleGuard allowedRoles={[Role.Client]} />,
                    children: [{ index: true, element: <ErrorBoundary><PurchasePackagePage /></ErrorBoundary> }],
                  },
                ],
              },

              // ── Owner: intake form builder ───────────────────────────────────
              {
                path: "intake-form-builder",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><SupportViewWriteGuard><IntakeFormBuilderPage /></SupportViewWriteGuard></ErrorBoundary> }],
              },

              // ── Owner: promo codes ──────────────────────────────────────────
              {
                path: "promo-codes",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><PromoCodeListPage /></ErrorBoundary> },
                  { path: "new", element: <ErrorBoundary><CreatePromoCodePage /></ErrorBoundary> },
                  { path: ":id", element: <ErrorBoundary><PromoCodeDetailPage /></ErrorBoundary> },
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
                    children: [{ index: true, element: <ErrorBoundary><SubmitIntakeFormPage /></ErrorBoundary> }],
                  },
                  {
                    path: "intake",
                    element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { index: true, element: <ErrorBoundary><IntakeFormListPage /></ErrorBoundary> },
                      { path: ":id", element: <ErrorBoundary><IntakeFormDetailPage /></ErrorBoundary> },
                    ],
                  },
                  {
                    path: "consent/new",
                    element: <RoleGuard allowedRoles={[Role.Client]} />,
                    children: [{ index: true, element: <ErrorBoundary><SignConsentFormPage /></ErrorBoundary> }],
                  },
                  {
                    path: "consent",
                    element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                    children: [
                      { index: true, element: <ErrorBoundary><ConsentFormListPage /></ErrorBoundary> },
                      { path: ":id", element: <ErrorBoundary><ConsentFormDetailPage /></ErrorBoundary> },
                    ],
                  },
                ],
              },

              // ── Shared: notifications ───────────────────────────────────────
              {
                path: "notifications",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><NotificationLogListPage /></ErrorBoundary> },
                ],
              },

              // ── Owner: billing ──────────────────────────────────────────────
              {
                path: "billing",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,       element: <ErrorBoundary><BillingPage /></ErrorBoundary> },
                  { path: "subscribe", element: <ErrorBoundary><SubscribePage /></ErrorBoundary> },
                  // W1 S2: POK sends the owner back here after its secure payment page.
                  { path: "pok-return", element: <ErrorBoundary><PokReturnPage /></ErrorBoundary> },
                ],
              },

              // ── Owner: studio profile ───────────────────────────────────────
              {
                path: "studios",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { path: "me", element: <ErrorBoundary><StudioProfilePage /></ErrorBoundary> },
                ],
              },

              // ── Owner: reports ───────────────────────────────────────────────
              {
                path: "reports",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><ReportsPage /></ErrorBoundary> },
                ],
              },

              // ── Owner: marketing campaigns ──────────────────────────────────
              {
                path: "campaigns",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true, element: <ErrorBoundary><CampaignsPage /></ErrorBoundary> },
                ],
              },

              // ── Artist (+ owner-as-artist): my earnings ─────────────────────
              {
                path: "earnings",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner]} />,
                children: [
                  { index: true, element: <ErrorBoundary><MyEarningsPage /></ErrorBoundary> },
                ],
              },

              // ── Owner + Artist: conduct reports ─────────────────────────────
              {
                path: "conduct-reports",
                element: <RoleGuard allowedRoles={[Role.Artist, Role.Owner]} />,
                children: [
                  { index: true, element: <ErrorBoundary><ConductReportsPage /></ErrorBoundary> },
                ],
              },

              // ── Shared: in-app messaging (client, artist, owner — not admin, see
              // messaging Decision 1) ─────────────────────────────────────────
              {
                path: "messages",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner]} />,
                children: [{ index: true, element: <ErrorBoundary><MessagesInboxPage /></ErrorBoundary> }],
              },

              // ── Owner: payments ─────────────────────────────────────────────
              {
                path: "payments",
                element: <RoleGuard allowedRoles={[Role.Owner, Role.Admin]} />,
                children: [
                  { index: true,            element: <ErrorBoundary><PaymentListPage /></ErrorBoundary> },
                  { path: "new",            element: <ErrorBoundary><CreatePaymentIntentPage /></ErrorBoundary> },
                  { path: ":appointmentId", element: <ErrorBoundary><PaymentDetailPage /></ErrorBoundary> },
                ],
              },

              // ── Client: deposit checkout ────────────────────────────────────
              {
                path: "pay/:paymentId",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Owner, Role.Artist, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><DepositCheckoutPage /></ErrorBoundary> }],
              },

              // ── Auth: account settings ───────────────────────────────────────
              {
                path: "account/change-password",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><ChangePasswordPage /></ErrorBoundary> }],
              },
              {
                path: "account/devices",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><SignedInDevicesPage /></ErrorBoundary> }],
              },
              {
                path: "account/change-email",
                element: <RoleGuard allowedRoles={[Role.Client, Role.Artist, Role.Owner, Role.Admin]} />,
                children: [{ index: true, element: <ErrorBoundary><RequestChangeEmailPage /></ErrorBoundary> }],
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
function ScrollRestorationRoot() {
  return (
    <>
      <ScrollRestoration />
      <Outlet />
    </>
  );
}

export const router = createBrowserRouter([{ element: <ScrollRestorationRoot />, children: routes }]);
