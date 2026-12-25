import { useState } from "react";
import { Outlet, useNavigate } from "react-router-dom";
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
import { withNavBadges } from "@/shared/utils/navSections";
import { QuickSearch } from "@/features/search/components/QuickSearch";
import { useQuickSearch } from "@/features/search/useQuickSearch";
import { quickSearchShortcut } from "@/features/search/quickSearchItems";
import type { NavSection } from "@/shared/types/navItem";
import { buildArtistSections } from "@/layouts/artistNavSections";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { signOut } from "@/features/auth/signOut";
import { FeedbackDialog } from "@/features/feedback/components/FeedbackDialog";
import { useSignalR } from "@/shared/hooks/useSignalR";
import { ReconnectingNotice } from "@/shared/components/ReconnectingNotice";
import { useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { MoneyStudioContext } from "@/shared/components/moneyStudioContext";
import { useGetMyConductReportsAsArtistQuery } from "@/features/conduct-reports/conductReportsApi";
import { useChatHub } from "@/features/messaging/useChatHub";
import { RoleHeaderBrand } from "@/shared/components/RoleHeaderBrand";
import { StudioContextLabel } from "@/shared/components/StudioContextLabel";
import { PolicyNoticeBar } from "@/features/policy-notice/components/PolicyNoticeBar";
import { MAIN_CONTENT_ID, SkipToContent } from "@/shared/components/SkipToContent";

export function ArtistLayout() {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const tenantId = useAppSelector((s) => s.auth.tenantId);
  const { reconnecting } = useSignalR(tenantId);
  useChatHub();
  const [feedbackOpen, setFeedbackOpen] = useState(false);
  const { navOpen, setNavOpen, revealTourId, onBeforeTourStep, onTourEnd, navModal } = useNavShell();

  const { data: myArtist } = useGetMyArtistQuery();
  const { data: studio } = useGetMyStudioQuery();
  const moneyStudio = studio ? { countryCode: studio.countryCode, currency: studio.currency } : null;
  const { data: openConductReports } = useGetMyConductReportsAsArtistQuery();
  const openConductReportCount = (openConductReports ?? []).filter((r) => r.status === "Open").length;
  const navSections: NavSection[] = withNavBadges(
    buildArtistSections({
      scheduleHref:  "/schedule",
      designsHref:   "/designs",
      reportsHref:   "/conduct-reports",
      portfolioHref: myArtist ? `/artists/${myArtist.id}` : null,
      notifications: true,
      tourIds:       true,
    }),
    { "Conduct Reports": openConductReportCount },
  );

  function handleLogout() {
    dispatch(signOut());
    navigate("/login", { replace: true });
  }

  const { ref: headerRef, folded: headerFolded } = useHeaderFold<HTMLElement>(HEADER_FOLD_BELOW_REM.artist);
  // PB4: the quick search (Ctrl K). Its row tops the sidebar and the drawer, not the header: the header has 7px
  // to spare on a 390px phone, and its fold is measured to the pixel (S05).
  const quickSearch = useQuickSearch();
  const navSearch = { onOpen: quickSearch.show, shortcut: quickSearchShortcut(), tourId: "artist-quick-search-nav" };
  return (
    <div data-theme="after-hours" data-app-shell className="flex flex-1 flex-col bg-background">
      <SkipToContent />
      <SuspensionBanner role="artist" />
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
        <RoleHeaderBrand folded={headerFolded} fit="artist" />
        <StudioContextLabel variant="header" />

        <NavDrawer sections={navSections} title="TattooOS" context={<StudioContextLabel variant="drawer" />} open={navOpen} onOpenChange={setNavOpen} revealTourId={revealTourId} modal={navModal} search={navSearch} />

        <HeaderActions
          onFeedback={() => setFeedbackOpen(true)}
          showMessages
          help={{ onBeforeTourStep, onTourEnd }}
          userMenu={<UserMenu onLogout={handleLogout} context={<StudioContextLabel variant="drawer" />} compact={headerFolded} />}
        />
      </header>

      <div className="flex flex-1 min-h-0">
        <AppSidebar sections={navSections} revealTourId={revealTourId} search={navSearch} />
        <div id={MAIN_CONTENT_ID} tabIndex={-1} className="flex-1 min-w-0 pb-[var(--cookie-bar-h,0px)] help-room focus:outline-none">
          {/* Staff screens show lek next to euro for Albanian EUR studios (spec Q3, 2026-10-26). */}
          <MoneyStudioContext.Provider value={moneyStudio}>
            <Outlet />
          </MoneyStudioContext.Provider>
        </div>
      </div>
      <FeedbackDialog open={feedbackOpen} onOpenChange={setFeedbackOpen} />
      <QuickSearch open={quickSearch.open} onOpenChange={quickSearch.setOpen} sections={navSections} scope="studio" />
      <ReconnectingNotice visible={reconnecting} />
    </div>
  );
}
