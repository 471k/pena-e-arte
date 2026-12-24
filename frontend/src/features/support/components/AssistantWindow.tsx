import { useId, useLayoutEffect, useRef, type KeyboardEvent, type ReactElement } from "react";
import { Link, useNavigate } from "react-router-dom";
import { ArrowLeft, X } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { ContactSupportPanel } from "@/features/help/components/ContactSupportPanel";
import { useMediaQuery } from "@/shared/hooks/useMediaQuery";
import { Role } from "@/shared/types/roles";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { closeAssistant, showInAssistant, useAssistantWindow } from "../assistantWindow";
import { HELP_SHEET_QUERY } from "../helpLayout";
import { useWindowFocus } from "../useWindowFocus";
import { useBelowHeader, usePageWaits } from "../useWindowPlace";
import { HelpHome } from "./HelpHome";

interface AssistantWindowProps {
  /** Owner and artist. */
  onFeedback?: () => void;
  /** Where the tour's targets are. */
  onTour?: () => void;
}

/**
 * The help window. Beside the page it is a dialog that doesn't block anything: the page stays usable, and the window stays
 * open from page to page. As a sheet (HELP_SHEET_QUERY) it is modal, because it covers everything.
 */
export function AssistantWindow({ onFeedback, onTour }: AssistantWindowProps): ReactElement {
  const { view, articleId, query } = useAssistantWindow();
  const role = useAppSelector((s) => s.auth.role);
  const navigate = useNavigate();
  const isSheet: boolean = useMediaQuery(HELP_SHEET_QUERY);
  const titleId: string = useId();
  const box = useRef<HTMLElement>(null);
  const body = useRef<HTMLDivElement>(null);
  const listPosition = useRef<number>(0);

  usePageWaits(isSheet);
  useBelowHeader(box);
  useWindowFocus(box, isSheet);

  // Each place starts at its top, and going back to the list of articles finds it where it was.
  const isList: boolean = view === "home" && articleId === null && query.length < 2;
  useLayoutEffect(() => {
    const element = body.current;
    if (!element) return;
    element.scrollTop = isList ? listPosition.current : 0;
    if (!isList) return;
    const remember = (): void => { listPosition.current = element.scrollTop; };
    element.addEventListener("scroll", remember, { passive: true });
    return () => element.removeEventListener("scroll", remember);
  }, [isList, view, articleId]);

  function handleKeyDown(e: KeyboardEvent): void {
    if (e.key !== "Escape" || e.defaultPrevented) return;
    e.stopPropagation();
    closeAssistant();
  }

  /** Beside the page the window stays, with the steps still in view. As a sheet it would hide the page it leads to. */
  function handleLeave(): void {
    if (isSheet) closeAssistant();
  }

  const isRequest: boolean = view === "person" && role !== null && role !== Role.Admin;

  return (
    <section
      ref={box}
      role="dialog"
      aria-modal={isSheet ? true : undefined}
      aria-labelledby={titleId}
      tabIndex={-1}
      onKeyDown={handleKeyDown}
      className={cn(
        "fixed right-[calc(16px+env(safe-area-inset-right,0px))] bottom-[calc(var(--help-bottom)+68px)] z-[19] flex flex-col overflow-hidden",
        "h-[min(640px,calc(100dvh-var(--help-top,0px)-var(--help-bottom)-80px))] w-[max(400px,min(25rem,50vw))]",
        "rounded-md border border-input bg-background text-foreground shadow-xl focus:outline-hidden",
        "help-sheet:inset-0 help-sheet:z-[1150] help-sheet:h-auto help-sheet:w-auto help-sheet:rounded-none help-sheet:border-0",
        "help-sheet:pt-[env(safe-area-inset-top,0px)] help-sheet:pb-[env(safe-area-inset-bottom,0px)]",
      )}
    >
      <header className="flex shrink-0 items-center gap-[4px] border-b border-rule py-[8px] pr-[8px] pl-[16px]">
        {isRequest && (
          <Button
            type="button" variant="ghost" size="icon" className="-ml-[12px] size-[40px]" aria-label="Back to help"
            onClick={() => showInAssistant({ view: "home" })}
          >
            <ArrowLeft className="size-[18px]" aria-hidden="true" />
          </Button>
        )}
        <h2 id={titleId} tabIndex={-1} className="min-w-0 flex-1 text-base font-semibold focus:outline-hidden">{isRequest ? "Talk to a person" : "Help"}</h2>
        <Button type="button" variant="ghost" size="icon" className="size-[40px]" aria-label="Close" onClick={closeAssistant}>
          <X className="size-[18px]" aria-hidden="true" />
        </Button>
      </header>

      {!isRequest && <PersonRow role={role} onLeave={handleLeave} />}

      <div ref={body} className="min-h-0 flex-1 overflow-y-auto overscroll-contain px-[16px] py-[16px]">
        {isRequest
          ? <ContactSupportPanel />
          : <HelpHome role={role} goTo={(path) => { handleLeave(); navigate(path); }} onFeedback={onFeedback} onTour={onTour} />}
      </div>
    </section>
  );
}

const PERSON_LINK = "inline-flex min-h-[40px] items-center text-left text-sm font-medium text-link underline underline-offset-4 hover:no-underline "
  + "rounded-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

/** Always there, above everything else (D6). */
function PersonRow({ role, onLeave }: { role: Role | null; onLeave: () => void }): ReactElement {
  return (
    <div className="shrink-0 border-b border-rule bg-muted px-[16px]">
      {role === null ? (
        <Link to="/contact" className={PERSON_LINK} onClick={onLeave}>Talk to a person</Link>
      ) : role === Role.Admin ? (
        <Link to="/platform/feedback" className={PERSON_LINK} onClick={onLeave}>Open the support requests</Link>
      ) : (
        <button type="button" className={PERSON_LINK} onClick={() => showInAssistant({ view: "person", articleId: null, query: "" })}>
          Talk to a person
        </button>
      )}
    </div>
  );
}
