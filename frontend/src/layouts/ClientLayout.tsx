import { useMemo } from "react";
import { Outlet, useLocation, useNavigate } from "react-router-dom";
import {
  CalendarDays, Palette, FileText, ScrollText, User, Building2, MessageCircle,
  ListOrdered, ListChecks, Package as PackageIcon, CreditCard, Layers,
} from "lucide-react";
import { ReadOnlyBanner } from "@/shared/components/ReadOnlyBanner";
import { PlanLimitBanner } from "@/shared/components/PlanLimitBanner";
import { SuspensionBanner } from "@/shared/components/SuspensionBanner";
import { UserMenu } from "@/shared/components/UserMenu";
import { HeaderActions } from "@/shared/components/HeaderActions";
import { HEADER_FOLD_BELOW_REM, useHeaderFold } from "@/shared/hooks/useHeaderFold";
import { NavDrawer } from "@/shared/components/NavDrawer";
import { AppSidebar } from "@/shared/components/AppSidebar";
import { SidebarToggle } from "@/shared/components/SidebarToggle";
import { useNavShell } from "@/shared/hooks/useNavShell";
import { withoutNavHrefs } from "@/shared/utils/navSections";
import type { NavSection } from "@/shared/types/navItem";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { ConfirmEmailNotice } from "@/features/auth/components/ConfirmEmailNotice";
import { signOut } from "@/features/auth/signOut";
import { useSignalR } from "@/shared/hooks/useSignalR";
import { ReconnectingNotice } from "@/shared/components/ReconnectingNotice";
import { useChatHub } from "@/features/messaging/useChatHub";
import { useGetPaymentCapabilitiesQuery } from "@/features/payments/paymentsApi";
import { useGiftCardAndPackageSales } from "@/features/payments/useGiftCardAndPackageSales";
import { RoleHeaderBrand } from "@/shared/components/RoleHeaderBrand";
import { StudioContextLabel } from "@/shared/components/StudioContextLabel";
import { PolicyNoticeBar } from "@/features/policy-notice/components/PolicyNoticeBar";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";

const ICON = "h-4 w-4";

const NAV_SECTIONS: NavSection[] = [
  {
    id: "overview",
    entries: [
      // C01: the client's home first, then the task. `end` so it doesn't also light up on one booking's page.
      { label: "My bookings",      href: "/my-appointments", icon: <ListChecks className={ICON} />, tourId: "client-bookings-nav", end: true },
      { label: "Book Appointment", href: "/book", icon: <CalendarDays className={ICON} />, tourId: "client-book-nav" },
    ],
  },
  {
    id: "studios",
    label: "Studios",
    entries: [
      { label: "My Studios", href: "/my-studios", icon: <Building2 className={ICON} />,     tourId: "client-my-studios-nav" },
      { label: "Messages",   href: "/messages",   icon: <MessageCircle className={ICON} />, tourId: "client-messages-nav" },
    ],
  },
  {
    id: "my-tattoos",
    label: "My tattoos",
    entries: [
      { label: "My Waitlist", href: "/waitlist/mine", icon: <ListOrdered className={ICON} />, tourId: "client-waitlist-nav" },
      { label: "My Designs",  href: "/designs",       icon: <Palette className={ICON} />,     tourId: "client-designs-nav" },
      // Shown only while packages are sold online (C-3): see PACKAGES_HREF below.
      { label: "Packages",    href: "/packages/buy",  icon: <PackageIcon className={ICON} /> },
      {
        id: "forms", label: "Forms", icon: <Layers className={ICON} />,
        children: [
          { label: "Intake Forms",  href: "/forms/intake",  icon: <FileText className={ICON} /> },
          { label: "Consent Forms", href: "/forms/consent", icon: <ScrollText className={ICON} /> },
        ],
      },
    ],
  },
  {
    id: "account",
    label: "Account",
    entries: [
      {
        id: "my-account", label: "My account", icon: <User className={ICON} />,
        children: [
          // `end` so "My Profile" doesn't also light up on /clients/me/payment-methods.
          { label: "My Profile",      href: "/clients/me",                 icon: <User className={ICON} />, end: true },
          // Shown only while saved cards are on: see PAYMENT_METHODS_HREF below.
          { label: "Payment Methods", href: "/clients/me/payment-methods", icon: <CreditCard className={ICON} />, tourId: "client-payment-methods-nav" },
        ],
      },
    ],
  },
];

/** Left out of the menu while the platform has it switched off, and while that is still loading: saved cards
 * (Payments:SavedCardsEnabled, backlog C-9) and buying packages (Payments:GiftCardAndPackageSalesEnabled, C-3). */
const PAYMENT_METHODS_HREF = "/clients/me/payment-methods";
const PACKAGES_HREF = "/packages/buy";

export function ClientLayout() {
  const dispatch  = useAppDispatch();
  const navigate  = useNavigate();
  const { pathname } = useLocation();
  const tenantId  = useAppSelector((s) => s.auth.tenantId);
  const { data: capabilities } = useGetPaymentCapabilitiesQuery(undefined, { skip: !tenantId });
  const savedCardsAvailable = capabilities?.savedCardsAvailable === true;
  const { onSale: packagesOnSale } = useGiftCardAndPackageSales({ skip: !tenantId });
  const sections = useMemo(
    () => withoutNavHrefs(NAV_SECTIONS, [
      ...(savedCardsAvailable ? [] : [PAYMENT_METHODS_HREF]),
      ...(packagesOnSale ? [] : [PACKAGES_HREF]),
    ]),
    [savedCardsAvailable, packagesOnSale],
  );
  const { reconnecting } = useSignalR(tenantId);
  useChatHub();
  const { navOpen, setNavOpen, revealTourId, onBeforeTourStep, onTourEnd, navModal } = useNavShell();

  function handleLogout() {
    dispatch(signOut());
    navigate("/login", { replace: true });
  }

  const { ref: headerRef, folded: headerFolded } = useHeaderFold<HTMLElement>(HEADER_FOLD_BELOW_REM.client);
  return (
    <div data-theme="after-hours" data-app-shell className="flex flex-1 flex-col bg-background">
      <SkipToContent />
      <SuspensionBanner role="client" />
      <ReadOnlyBanner />
      <PlanLimitBanner />
      <PolicyNoticeBar />
      {/* The header's padding and gaps are px, not rem: at 200% text on a 320px phone the rem spacing doubled and
          pushed the account menu 68px off-screen (28px at 360px). Text and controls still scale; WCAG 1.4.4
          asks for text to resize, not the space between controls. At 100% text 16px = 1rem, so nothing moves. */}
      <header ref={headerRef} data-pinned-shell className="@container flex items-center gap-[8px] px-[16px] sm:px-6 h-14 border-b bg-background sticky top-0 z-20">
        <SidebarToggle />
        {/* Folded, the wordmark gives its room to the controls (S05: 200% text on a phone): the brand
            shrinks to the micro mark. */}
        <RoleHeaderBrand folded={headerFolded} fit="client" />
        <StudioContextLabel variant="header" />

        <NavDrawer sections={sections} title="TattooOS" context={<StudioContextLabel variant="drawer" />} open={navOpen} onOpenChange={setNavOpen} revealTourId={revealTourId} modal={navModal} />

        <HeaderActions
          showMessages
          help={{ onBeforeTourStep, onTourEnd, showPaymentMethodsTourStep: savedCardsAvailable }}
          userMenu={<UserMenu onLogout={handleLogout} context={<StudioContextLabel variant="drawer" />} compact={headerFolded} />}
        />
      </header>

      <div className="flex flex-1 min-h-0">
        <AppSidebar sections={sections} revealTourId={revealTourId} />
        <div id={MAIN_CONTENT_ID} tabIndex={-1} className="flex-1 min-w-0 pb-[var(--cookie-bar-h,0px)] help-room focus:outline-none">
          {/* The booking page shows the same notice inside its own column. */}
          {pathname !== "/book" && <ConfirmEmailNotice about="records" layout="strip" />}
          <Outlet />
        </div>
      </div>
      <ReconnectingNotice visible={reconnecting} />
    </div>
  );
}
