import { useId, useLayoutEffect, useRef, useState, type KeyboardEvent, type ReactElement } from "react";
import { Link, useLocation, useNavigate } from "react-router-dom";
import { ArrowLeft, Plus, X } from "lucide-react";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { useElapsed } from "@/app/useElapsed";
import { ContactSupportPanel } from "@/features/help/components/ContactSupportPanel";
import { HelpLoading } from "@/features/help/components/HelpContentStatus";
import { useHelpContent } from "@/features/help/loadHelpContent";
import { useMediaQuery } from "@/shared/hooks/useMediaQuery";
import { Role } from "@/shared/types/roles";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { useCookieNoticeAccepted } from "@/shared/utils/cookieNotice";
import { ownerOf } from "../askAssistant";
import { closeAssistant, showInAssistant, useAssistantWindow } from "../assistantWindow";
import { HELP_SHEET_QUERY } from "../helpLayout";
import { showOnPage } from "../showOnPage";
import { useGetSupportConfigQuery } from "../supportApi";
import { chatLeft, chatOf } from "../supportChatSlice";
import { useWindowFocus } from "../useWindowFocus";
import { useBelowHeader, usePageWaits } from "../useWindowPlace";
import { requestDraft } from "../requestDraft";
import { AssistantChat } from "./AssistantChat";
import { GuestRequestForm } from "./GuestRequestForm";
import { HelpHome } from "./HelpHome";

/** How long the window waits to hear whether the assistant is on. Longer, and it is the articles. */
const CONFIG_WAIT_MS = 2_500;
const ACCEPT_THE_NOTICE = "Accept the cookie notice to chat.";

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
  const chat = useAppSelector((s) => chatOf(s.supportChat, ownerOf(s)));
  const hasChat: boolean = chat.exchanges.length > 0;
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const location = useLocation();
  const config = useGetSupportConfigQuery({ guest: role === null });
  const hasWaited: boolean = useElapsed(CONFIG_WAIT_MS);
  const [cameTooLate, setCameTooLate] = useState<boolean>(false);
  if (hasWaited && config.isLoading && !cameTooLate) setCameTooLate(true);
  const acceptedNotice: boolean = useCookieNoticeAccepted();
  const isSheet: boolean = useMediaQuery(HELP_SHEET_QUERY);
  const titleId: string = useId();
  const box = useRef<HTMLElement>(null);
  const body = useRef<HTMLDivElement>(null);
  const listPosition = useRef<number>(0);

  // "Off", "no answer" and "too late" are the same: the window is the articles, with no word about an assistant. A late yes
  // counts from the next time it opens, so nothing changes under the person's hand.
  const isOn: boolean = config.data?.assistantEnabled === true && !cameTooLate;
  // Its first place. An article or a search asked for from outside is shown without waiting for the assistant.
  const isHome: boolean = view === "home" && articleId === null && query === "";
  const isOpening: boolean = isHome && config.isLoading && !hasWaited;
  // Nothing about a visitor is kept before they accepted the notice, so no chat either.
  const canChat: boolean = isOn && (role !== null || acceptedNotice);
  // Where a visitor has no form in the window, the contact page is their way to a person; the admin has the inbox.
  const canWrite: boolean = role === null ? config.data?.guestRequestsEnabled === true : role !== Role.Admin;
  const takesPictures: boolean = config.data?.screenshotsEnabled === true;
  const isRequest: boolean = canWrite && (view === "person" || view === "new-request");
  // Not over an article or a search that is open, as when a visitor accepts the notice while reading.
  const isChat: boolean = canChat && isHome;

  // Both the chat and the articles need the text, so it loads while the server is asked.
  useHelpContent(true);
  usePageWaits(isSheet);
  useBelowHeader(box);
  useWindowFocus(box, isSheet, !isOpening);

  // Each place starts at its top, and going back to the list of articles finds it where it was.
  const isList: boolean = !isRequest && !isChat && articleId === null && query.length < 2;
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

  function goTo(path: string): void {
    handleLeave();
    if (path !== location.pathname + location.search) navigate(path);
  }

  function showMe(path: string, target: string | null): void {
    goTo(path);
    if (target) showOnPage(target, (control) => overlaps(box.current?.getBoundingClientRect(), control), closeAssistant);
  }

  function toPerson(): void {
    if (canWrite) showInAssistant({ view: "new-request", articleId: null, query: "" });
    else goTo(role === null ? "/contact" : "/platform/feedback");
  }

  function newChat(): void {
    dispatch(chatLeft());
    if (!isSheet) box.current?.querySelector<HTMLElement>("[data-first-focus]")?.focus();
  }

  const title: string = isRequest ? "Talk to a person" : isChat ? "TattooOS assistant" : "Help";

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
        {(isRequest || (canChat && !isChat)) && (
          <Button
            type="button" variant="ghost" size="icon" className="-ml-[12px] size-[40px]" aria-label={canChat ? "Back to the chat" : "Back to help"}
            onClick={() => showInAssistant({ view: "home", articleId: null, query: "" })}
          >
            <ArrowLeft className="size-[18px]" aria-hidden="true" />
          </Button>
        )}
        <h2 id={titleId} tabIndex={-1} className="min-w-0 text-base font-semibold focus:outline-hidden">{title}</h2>
        {isChat && <span className="ml-[4px] rounded-full bg-accent px-[8px] py-[2px] text-xs font-medium text-accent-foreground">AI</span>}
        <span className="flex-1" />
        {isChat && hasChat && (
          <Button type="button" variant="ghost" size="icon" className="size-[40px]" aria-label="Start a new chat" title="Start a new chat" onClick={newChat}>
            <Plus className="size-[18px]" aria-hidden="true" />
          </Button>
        )}
        <Button type="button" variant="ghost" size="icon" className="size-[40px]" aria-label="Close" onClick={closeAssistant}>
          <X className="size-[18px]" aria-hidden="true" />
        </Button>
      </header>

      {!isRequest && <PersonRow role={role} canWrite={canWrite} onLeave={handleLeave} canBrowse={isChat} />}

      {isChat ? (
        <AssistantChat isSheet={isSheet} goTo={goTo} showMe={showMe} toPerson={toPerson} staysWithPerson={canWrite} takesPictures={takesPictures} newChat={newChat} />
      ) : (
        <div ref={body} className="min-h-0 flex-1 overflow-y-auto overscroll-contain px-[16px] py-[16px]">
          {isRequest ? (role === null ? <GuestRequestForm takesPictures={takesPictures} />
            : <ContactSupportPanel key={view} draft={requestDraft(chat)} startsWriting={view === "new-request"} takesPictures={takesPictures} />)
            : isOpening ? <HelpLoading />
              : <HelpHome notice={isOn && !canChat ? ACCEPT_THE_NOTICE : undefined} role={role} goTo={goTo} onFeedback={onFeedback} onTour={onTour} />}
        </div>
      )}
    </section>
  );
}

const PERSON_LINK = "inline-flex min-h-[40px] items-center text-left text-sm font-medium text-link underline underline-offset-4 hover:no-underline "
  + "rounded-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

function overlaps(a: DOMRect | undefined, b: DOMRect): boolean {
  return a !== undefined && a.left < b.right && a.right > b.left && a.top < b.bottom && a.bottom > b.top;
}

/** Always there, above everything else (D6). In the chat the way to the articles stands beside it. */
function PersonRow({ role, canWrite, onLeave, canBrowse }: { role: Role | null; canWrite: boolean; onLeave: () => void; canBrowse: boolean }): ReactElement {
  return (
    <div className="flex shrink-0 flex-wrap justify-between gap-x-[16px] border-b border-rule bg-muted px-[16px]">
      {canWrite ? (
        <button type="button" className={PERSON_LINK} onClick={() => showInAssistant({ view: "person", articleId: null, query: "" })}>
          Talk to a person
        </button>
      ) : role === Role.Admin ? (
        <Link to="/platform/feedback" className={PERSON_LINK} onClick={onLeave}>Open the support requests</Link>
      ) : (
        <Link to="/contact" className={PERSON_LINK} onClick={onLeave}>Talk to a person</Link>
      )}
      {canBrowse && (
        <button type="button" className={PERSON_LINK} onClick={() => showInAssistant({ view: "articles", articleId: null, query: "" })}>
          Browse articles
        </button>
      )}
    </div>
  );
}
