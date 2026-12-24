import { lazy, Suspense, useEffect, useLayoutEffect, type ReactElement } from "react";
import { createPortal } from "react-dom";
import { useLocation, useNavigate } from "react-router-dom";
import { MessageCircleQuestionMark, X } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { prefetchPage } from "@/app/chunkReload";
import { HelpLoadError, HelpLoading } from "@/features/help/components/HelpContentStatus";
import { OPEN_HELP_ARTICLE_EVENT, OPEN_HELP_SEARCH_EVENT } from "@/features/help/openHelpArticle";
import { useOnboardingTour } from "@/features/help/useOnboardingTour";
import { useGetNewSupportAnswersQuery } from "@/features/feedback/feedbackApi";
import type { OwnerTourFacts } from "@/features/help/tours/ownerTour";
import { ErrorBoundary } from "@/shared/components/ErrorBoundary";
import type { TourStep } from "@/shared/components/OnboardingTour";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import {
  closeAssistant, isAssistantOpen, openAssistant, openAssistantSearch, registerAssistantHost, useAssistantWindow,
} from "../assistantWindow";
import { HELP_BUTTON_ATTR } from "../helpLayout";
import { asksForRequest, withoutRequest } from "../requestLink";

/** The layout's tour wiring, which HeaderActions passes through unchanged. */
export interface AssistantTourProps {
  onBeforeTourStep?: (step: TourStep) => void;
  /** Called when the tour is completed or skipped (the layout makes its nav drawer modal again). */
  onTourEnd?: () => void;
  /** Client only: include the tour's "Payment Methods" step (shown only while saved cards are on, C-9). */
  showPaymentMethodsTourStep?: boolean;
  /** Owner only: whether each conditional owner step's target will render, `undefined` while still loading.
   * The owner tour waits for it and leaves out the steps whose targets won't render. */
  ownerTourFacts?: OwnerTourFacts;
}

interface AssistantHostProps extends AssistantTourProps {
  /** Owner and artist: "Send feedback", the window's last item. */
  onFeedback?: () => void;
  /** False on a public page: its header has none of the controls the tours point at. */
  tours?: boolean;
}

const loadWindow = () => import("./AssistantWindow");
const AssistantWindow = lazy(() => loadWindow().then((module) => ({ default: module.AssistantWindow })));

/**
 * Help, everywhere (SUPPORT-ASSISTANT 16.1): a round button in the corner and, once it is asked for, a window beside the
 * page, or over the whole screen on a phone. It also runs the onboarding tours, as the Help panel it replaced did, and
 * answers Shift+? and the quick search's events.
 *
 * Both parts are children of <body>: the header can't clip them, and index.css gives them the open page's colours. Only
 * the button is in the first script. While an admin looks at a studio there is none (D13).
 */
export function AssistantHost(props: AssistantHostProps): ReactElement | null {
  const impersonating: boolean = useAppSelector((s) => Boolean(s.auth.impersonation));
  return impersonating ? null : <Host {...props} />;
}

function Host({
  onBeforeTourStep, onTourEnd, showPaymentMethodsTourStep = false, ownerTourFacts, onFeedback, tours = true,
}: AssistantHostProps): ReactElement {
  const { open } = useAssistantWindow();
  const role = useAppSelector((s) => s.auth.role);
  const location = useLocation();
  const navigate = useNavigate();
  const { tourElement, restartTour } = useOnboardingTour(
    tours ? role : null, onBeforeTourStep, onTourEnd, showPaymentMethodsTourStep, ownerTourFacts,
  );

  // The admin answers requests and sends none.
  const { data: newAnswers } = useGetNewSupportAnswersQuery(undefined, { skip: role === null || role === Role.Admin, refetchOnFocus: true });
  const hasNewAnswer: boolean = !open && (newAnswers?.count ?? 0) > 0;

  useLayoutEffect(registerAssistantHost, []);

  useEffect(() => {
    function onKey(e: KeyboardEvent): void {
      const target = e.target as HTMLElement;
      const isTyping: boolean = ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName) || target.isContentEditable;
      if (e.key !== "?" || !e.shiftKey || isTyping) return;
      e.preventDefault();
      // Under an open dialog the window could be neither seen nor used.
      if (document.querySelector('[role="dialog"][data-state="open"], [role="alertdialog"][data-state="open"]')) return;
      openAssistant();
    }
    // An article outside this role's guides simply shows the window's home, as an unknown id always has.
    const onArticle = (e: Event): void => openAssistant({ view: "articles", articleId: (e as CustomEvent<string>).detail });
    const onSearch = (e: Event): void => openAssistantSearch((e as CustomEvent<string>).detail);
    window.addEventListener("keydown", onKey);
    window.addEventListener(OPEN_HELP_ARTICLE_EVENT, onArticle);
    window.addEventListener(OPEN_HELP_SEARCH_EVENT, onSearch);
    return () => {
      window.removeEventListener("keydown", onKey);
      window.removeEventListener(OPEN_HELP_ARTICLE_EVENT, onArticle);
      window.removeEventListener(OPEN_HELP_SEARCH_EVENT, onSearch);
    };
  }, []);

  const isSentToRequest: boolean = role !== null && asksForRequest(location.search);
  useEffect(() => {
    if (!isSentToRequest) return;
    openAssistant({ view: "person" });
    navigate({ pathname: location.pathname, search: withoutRequest(location.search), hash: location.hash }, { replace: true });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, when the address asks for it
  }, [isSentToRequest]);

  return (
    <>
      {tourElement}
      {createPortal(
        <>
          {open && (
            <ErrorBoundary fallback={<Waiting><HelpLoadError /></Waiting>}>
              <Suspense fallback={<Waiting><HelpLoading /></Waiting>}>
                <AssistantWindow
                  onFeedback={onFeedback && (() => { closeAssistant(); onFeedback(); })}
                  onTour={tours && role ? () => { closeAssistant(); restartTour(); } : undefined}
                />
              </Suspense>
            </ErrorBoundary>
          )}
          <button
            type="button"
            {...{ [HELP_BUTTON_ATTR]: "" }}
            data-tour={tours && role ? `${role}-help-button` : undefined}
            aria-label={open ? "Close help" : hasNewAnswer ? "Open help. You have an answer" : "Open help"}
            title={open ? undefined : hasNewAnswer ? "You have an answer" : "Help"}
            onPointerEnter={() => prefetchPage(loadWindow)}
            onClick={() => (isAssistantOpen() ? closeAssistant() : openAssistant(hasNewAnswer ? { view: "person" } : undefined))}
            className={cn(
              "fixed right-[calc(16px+env(safe-area-inset-right,0px))] bottom-(--help-bottom) z-[19] flex size-[56px] items-center justify-center",
              "rounded-full bg-primary text-primary-foreground shadow-lg transition-colors hover:bg-primary/90 max-sm:size-[48px]",
              "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background",
              open && "help-sheet:hidden",
            )}
          >
            {open
              ? <X className="size-[24px]" aria-hidden="true" />
              : <MessageCircleQuestionMark className="size-[24px]" aria-hidden="true" />}
            {hasNewAnswer && (
              <span data-new-answer="" className="absolute top-0 right-0 size-[14px] rounded-full border-2 border-background bg-destructive-text" aria-hidden="true" />
            )}
          </button>
        </>,
        document.body,
      )}
    </>
  );
}

/** While the window's own code loads, or when it can't be loaded. */
function Waiting({ children }: { children: ReactElement }): ReactElement {
  return (
    <div
      className="fixed right-[16px] bottom-[calc(var(--help-bottom)+68px)] z-[19] w-[min(320px,calc(100vw-32px))] rounded-md border border-input
                 bg-background px-4 text-foreground shadow-xl help-sheet:z-[1150]"
    >
      {children}
    </div>
  );
}
