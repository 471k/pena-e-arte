import type { ReactNode } from "react";
import { Menu } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import {
  Sheet, SheetContent, SheetDescription, SheetHeader, SheetTitle,
} from "@/shared/components/ui/sheet";
import { SidebarNav, type NavSearch } from "@/shared/components/SidebarNav";
import { isOnboardingTourEvent } from "@/shared/utils/onboardingTourDom";
import type { NavSection } from "@/shared/types/navItem";

interface NavDrawerProps {
  sections: NavSection[];
  title: string;
  open: boolean;
  onOpenChange: (open: boolean) => void;
  revealTourId?: string | null;
  /** False while the onboarding tour drives the drawer — see useNavShell. */
  modal?: boolean;
  /** Rendered above the nav sections, e.g. the owner's Owner/Artist switch, which a phone has nowhere else. */
  top?: ReactNode;
  /** Which studio and role this is (S08): below `sm` the header has no room for it, so the drawer says it. */
  context?: ReactNode;
  /** Staff layouts: the quick search's row above the sections. Choosing it closes the drawer. */
  search?: NavSearch;
}

/** Below `lg` the sidebar is replaced by this slide-in drawer, rendering the same sections and groups. */
export function NavDrawer({ sections, title, open, onOpenChange, revealTourId, modal = true, top, context, search }: NavDrawerProps) {
  return (
    <>
      <Button
        variant="ghost"
        size="icon"
        className="h-8 w-8 lg:hidden"
        aria-label="Open navigation menu"
        onClick={() => onOpenChange(true)}
      >
        <Menu className="h-5 w-5" />
      </Button>

      <Sheet open={open} onOpenChange={onOpenChange} modal={modal}>
        <SheetContent
          side="left"
          className="w-72 flex flex-col gap-1 overflow-y-auto"
          // The onboarding tour opens this drawer to point at nav links; a click on the tour's own
          // Next/Back buttons is "outside" the drawer for Radix and would close it mid-tour.
          onInteractOutside={(e) => { if (isOnboardingTourEvent(e.target)) e.preventDefault(); }}
        >
          <SheetHeader>
            <SheetTitle>{title}</SheetTitle>
            {context && <SheetDescription asChild><div>{context}</div></SheetDescription>}
          </SheetHeader>
          {top && <div className="mt-2 px-1">{top}</div>}
          <div className="mt-2">
            <SidebarNav
              sections={sections}
              touch
              revealTourId={revealTourId}
              onNavigate={() => onOpenChange(false)}
              ariaLabel="Mobile navigation"
              search={search}
            />
          </div>
        </SheetContent>
      </Sheet>
    </>
  );
}
