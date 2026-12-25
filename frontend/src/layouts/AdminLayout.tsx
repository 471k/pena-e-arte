import { Outlet, useNavigate } from "react-router-dom";
import { Activity, BarChart3, Bot, Building2, CreditCard, FileText, HeartPulse, HelpCircle, LayoutDashboard, MailCheck, MessageSquare, Receipt, ScrollText, Share2, ShieldAlert, Landmark, TrendingUp } from "lucide-react";
import { TattooOSLogo } from "@/shared/components/TattooOSLogo";
import { UserMenu } from "@/shared/components/UserMenu";
import { HeaderActions } from "@/shared/components/HeaderActions";
import { HEADER_FOLD_BELOW_REM, useHeaderFold } from "@/shared/hooks/useHeaderFold";
import { NavDrawer } from "@/shared/components/NavDrawer";
import { AppSidebar } from "@/shared/components/AppSidebar";
import { SidebarToggle } from "@/shared/components/SidebarToggle";
import { useNavShell } from "@/shared/hooks/useNavShell";
import { withNavBadges } from "@/shared/utils/navSections";
import { QuickSearch } from "@/features/search/components/QuickSearch";
import { useQuickSearch } from "@/features/search/useQuickSearch";
import { quickSearchShortcut } from "@/features/search/quickSearchItems";
import type { NavSection } from "@/shared/types/navItem";
import { useAppDispatch } from "@/app/hooks";
import { signOut } from "@/features/auth/signOut";
import { useGetFeedbackReportsQuery } from "@/features/feedback/feedbackApi";
import { useGetPlatformConductReportsQuery } from "@/features/conduct-reports/conductReportsApi";
import { useGetInvoicesToIssueCountQuery } from "@/features/platform/platformApi";
import { useAdminNotificationHub } from "@/shared/hooks/useAdminNotificationHub";
import { PolicyNoticeBar } from "@/features/policy-notice/components/PolicyNoticeBar";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";

const ICON = "h-4 w-4";

const NAV_SECTIONS: NavSection[] = [
  {
    id: "overview",
    entries: [
      { label: "Dashboard", href: "/platform", icon: <LayoutDashboard className={ICON} />, tourId: "admin-dashboard-nav", end: true },
    ],
  },
  {
    id: "observe",
    label: "Observe",
    entries: [
      { label: "Health",       href: "/platform/health",    icon: <HeartPulse className={ICON} /> },
      { label: "Live Traffic", href: "/platform/traffic",   icon: <Activity className={ICON} />,   tourId: "admin-traffic-nav" },
      { label: "Reports",      href: "/platform/reports",   icon: <BarChart3 className={ICON} /> },
      { label: "Audit Log",    href: "/platform/audit-log", icon: <ScrollText className={ICON} />, tourId: "admin-audit-log-nav" },
    ],
  },
  {
    id: "customers",
    label: "Customers",
    entries: [
      { label: "Studios",   href: "/platform/studios",   icon: <Building2 className={ICON} />, tourId: "admin-studios-nav" },
      { label: "Referrals", href: "/platform/referrals", icon: <Share2 className={ICON} /> },
      {
        id: "billing", label: "Billing", icon: <Landmark className={ICON} />,
        children: [
          { label: "Plans",         href: "/platform/plans",         icon: <CreditCard className={ICON} />, tourId: "admin-plans-nav" },
          { label: "Subscriptions", href: "/platform/subscriptions", icon: <Receipt className={ICON} />,    tourId: "admin-subscriptions-nav" },
          { label: "Offer step-ups", href: "/platform/launch-offer-step-ups", icon: <TrendingUp className={ICON} /> },
          { label: "Invoices to issue", href: "/platform/invoices", icon: <FileText className={ICON} />, tourId: "admin-invoices-nav" },
        ],
      },
    ],
  },
  {
    id: "support",
    label: "Support",
    entries: [
      { label: "Feedback",        href: "/platform/feedback",        icon: <MessageSquare className={ICON} /> },
      { label: "Conduct Reports", href: "/platform/conduct-reports", icon: <ShieldAlert className={ICON} />, tourId: "admin-conduct-reports-nav" },
      { label: "Support figures", href: "/platform/support-figures", icon: <Bot className={ICON} /> },
      { label: "Help Insights",   href: "/platform/help-insights",   icon: <HelpCircle className={ICON} /> },
      { label: "Policy notices",  href: "/platform/policy-notices",  icon: <MailCheck className={ICON} /> },
    ],
  },
];

export function AdminLayout() {
  useAdminNotificationHub();
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const { navOpen, setNavOpen, revealTourId, onBeforeTourStep, onTourEnd, navModal } = useNavShell();
  // What the TattooOS team has to answer. A request to a studio is the studio's (SUPPORT-ASSISTANT 17.2).
  const { data: openFeedback } = useGetFeedbackReportsQuery({ status: "Open", reader: "PlatformAdmin" });
  const openCount = openFeedback?.length ?? 0;
  const { data: openConductReports } = useGetPlatformConductReportsQuery({ status: "Open" });
  const openConductReportCount = openConductReports?.length ?? 0;
  const { data: invoicesToIssue } = useGetInvoicesToIssueCountQuery();
  const navSections: NavSection[] = withNavBadges(NAV_SECTIONS, {
    "Feedback": openCount,
    "Conduct Reports": openConductReportCount,
    // RUN17 (D3): fiscal invoices due or overdue.
    "Invoices to issue": invoicesToIssue?.open ?? 0,
  });

  function handleLogout() {
    dispatch(signOut());
    navigate("/login", { replace: true });
  }

  const { ref: headerRef, folded: headerFolded } = useHeaderFold<HTMLElement>(HEADER_FOLD_BELOW_REM.admin);
  // PB4: the quick search (Ctrl K). Its row tops the sidebar and the drawer, not the header: the header has 7px
  // to spare on a 390px phone, and its fold is measured to the pixel (S05).
  const quickSearch = useQuickSearch();
  const navSearch = { onOpen: quickSearch.show, shortcut: quickSearchShortcut(), tourId: "admin-quick-search-nav" };
  return (
    <div data-theme="after-hours" data-app-shell className="flex flex-1 flex-col bg-background">
      <SkipToContent />
      <PolicyNoticeBar />
      {/* The header's padding and gaps are px, not rem: at 200% text on a 320px phone the rem spacing doubled and
          pushed the account menu 68px off-screen (28px at 360px). Text and controls still scale; WCAG 1.4.4
          asks for text to resize, not the space between controls. At 100% text 16px = 1rem, so nothing moves. */}
      <header ref={headerRef} data-pinned-shell className="flex items-center gap-[8px] px-[16px] sm:px-6 h-14 border-b bg-background sticky top-0 z-20">
        <SidebarToggle />
        <TattooOSLogo variant="micro" height={20} decorative />
        {/* Folded, the title gives its room to the controls (S05: 200% text on a phone); the drawer still names it. */}
        {!headerFolded && <span className="font-semibold tracking-tight">Platform Admin</span>}

        <NavDrawer sections={navSections} title="Platform Admin" open={navOpen} onOpenChange={setNavOpen} revealTourId={revealTourId} modal={navModal} search={navSearch} />

        {/* Help is the admin's only foldable control, so it stays inline: a one-item menu would save nothing. */}
        <HeaderActions
          help={{ onBeforeTourStep, onTourEnd }}
          userMenu={<UserMenu onLogout={handleLogout} compact={headerFolded} />}
        />
      </header>

      <div className="flex flex-1 min-h-0">
        <AppSidebar sections={navSections} revealTourId={revealTourId} search={navSearch} />
        <div id={MAIN_CONTENT_ID} tabIndex={-1} className="flex-1 min-w-0 pb-[var(--cookie-bar-h,0px)] help-room focus:outline-none">
          <Outlet />
        </div>
      </div>
      <QuickSearch open={quickSearch.open} onOpenChange={quickSearch.setOpen} sections={navSections} scope="platform" />
    </div>
  );
}
