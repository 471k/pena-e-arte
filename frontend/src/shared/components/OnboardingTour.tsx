import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useLocation, useNavigate } from "react-router-dom";
import { X } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { useEscapeKey } from "@/shared/hooks/useEscapeKey";
import { SCREEN_MARGIN, shiftIntoView } from "./tourPlacement";

export interface TourStep {
  targetSelector: string;
  title: string;
  body: string;
  placement?: "top" | "bottom" | "left" | "right";
  route?: string;
  /** The target is a header control shown from `sm` up, with a copy at the top of the nav drawer
   *  below that (the owner's Owner/Artist switch). The layout opens the drawer below `sm` only. */
  inNavDrawerBelowSm?: boolean;
}

export interface OnboardingTourProps {
  steps: TourStep[];
  onComplete: () => void;
  onSkip: () => void;
  /** Called once per step, before the target element is searched for —
   *  use this to open a container (e.g. a mobile nav drawer) that the
   *  step's target may be hidden inside. */
  onBeforeStep?: (step: TourStep) => void;
}

const MAX_POLL_ATTEMPTS = 20;
const DUPLICATE_MATCH_POLL_ATTEMPTS = 4;
const POLL_INTERVAL_MS = 50;
const SPOTLIGHT_PADDING = 6;

// A target selector can match more than one element at once — e.g. a nav item
// rendered both in the always-in-DOM desktop nav and in a mobile NavDrawer's
// Sheet content. The hidden one (display:none, zero-size) is often first in
// DOM order, so a plain first-match lookup can silently target it while a
// visible copy is still mounting (e.g. a drawer sliding open). Only bother
// checking layout when there's more than one candidate — with a single match
// (the overwhelming common case) there's no ambiguity to resolve, and jsdom
// (no real layout engine, every rect reads 0×0) would otherwise make every
// step pay the full poll timeout for nothing.
//
// A target inside a `hidden` subtree (a collapsed Studio Settings group, E05c) is in the DOM but has no
// box: measuring it spotlit a 12x12 square at (-6,-6) and nothing failed. It counts as not there yet, so
// the step keeps polling while whatever opens it (the step's route, onBeforeStep) commits, and is skipped
// if it never opens. `closest("[hidden]")` works in jsdom too, unlike a size check.
function resolveTarget(selector: string): { el: Element | null; ambiguous: boolean } {
  const candidates = Array.from(document.querySelectorAll(selector)).filter((el) => !el.closest("[hidden]"));
  if (candidates.length <= 1) return { el: candidates[0] ?? null, ambiguous: false };
  for (const el of candidates) {
    const rect = el.getBoundingClientRect();
    if (rect.width > 0 && rect.height > 0) return { el, ambiguous: false };
  }
  return { el: candidates[0], ambiguous: true };
}

export function OnboardingTour({ steps, onComplete, onSkip, onBeforeStep }: OnboardingTourProps) {
  const [stepIndex, setStepIndex] = useState(0);
  const [targetRect, setTargetRect] = useState<DOMRect | null>(null);
  const navigate = useNavigate();
  const location = useLocation();

  const step = steps[stepIndex] as TourStep | undefined;

  useEscapeKey(true, onSkip);

  // Resolve the current step's target: navigate if needed, then poll for the
  // element (route changes render asynchronously) up to ~1s before giving up.
  useEffect(() => {
    if (!step) return;
    onBeforeStep?.(step);
    let cancelled = false;
    let rafId1 = 0;
    let rafId2 = 0;
    let pollTimer: ReturnType<typeof setTimeout> | undefined;

    function measure(attempt: number) {
      if (cancelled) return;
      const { el, ambiguous } = resolveTarget(step!.targetSelector);
      if (!el) {
        if (attempt < MAX_POLL_ATTEMPTS) {
          pollTimer = setTimeout(() => measure(attempt + 1), POLL_INTERVAL_MS);
        } else {
          skipUnresolvableStep();
        }
        return;
      }
      // Multiple matches and none visible yet (e.g. a drawer still sliding
      // open) — give it a short window before settling for the first match.
      if (ambiguous && attempt < DUPLICATE_MATCH_POLL_ATTEMPTS) {
        pollTimer = setTimeout(() => measure(attempt + 1), POLL_INTERVAL_MS);
        return;
      }
      // A target inside a scrollable container (the sidebar/drawer nav) may sit below its fold —
      // scroll it into view first, then measure, so the spotlight lands on what the user can see.
      if (typeof el.scrollIntoView === "function") el.scrollIntoView({ block: "nearest", inline: "nearest" });
      setTargetRect(el.getBoundingClientRect());
    }

    // Clear the previous step's rect immediately so the spotlight doesn't briefly
    // show the wrong step while the new target is being located.
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setTargetRect(null);

    if (step.route && location.pathname !== step.route) {
      navigate(step.route);
      rafId1 = requestAnimationFrame(() => {
        rafId2 = requestAnimationFrame(() => measure(0));
      });
    } else if (onBeforeStep) {
      // onBeforeStep may trigger a state update elsewhere (e.g. opening a
      // drawer) to reveal the target — that update hasn't committed to the
      // DOM yet in this same synchronous tick, so measuring immediately
      // would only see whatever was already there before the update.
      rafId1 = requestAnimationFrame(() => {
        rafId2 = requestAnimationFrame(() => measure(0));
      });
    } else {
      measure(0);
    }

    function skipUnresolvableStep() {
      if (cancelled) return;
      goToStep(stepIndex + 1);
    }

    return () => {
      cancelled = true;
      cancelAnimationFrame(rafId1);
      cancelAnimationFrame(rafId2);
      if (pollTimer) clearTimeout(pollTimer);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stepIndex]);

  // Recompute position on resize/scroll while a step's target is showing.
  useEffect(() => {
    if (!step || !targetRect) return;
    function recompute() {
      const { el } = resolveTarget(step!.targetSelector);
      if (el) setTargetRect(el.getBoundingClientRect());
    }
    window.addEventListener("resize", recompute);
    window.addEventListener("scroll", recompute, true);
    const { el } = resolveTarget(step.targetSelector);
    const observer = new ResizeObserver(recompute);
    if (el) observer.observe(el);
    return () => {
      window.removeEventListener("resize", recompute);
      window.removeEventListener("scroll", recompute, true);
      observer.disconnect();
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [stepIndex, !!targetRect]);

  function goToStep(nextIndex: number) {
    if (nextIndex >= steps.length) {
      onComplete();
      return;
    }
    setStepIndex(nextIndex);
  }

  if (!step) return null;

  // Portalled to <body>: rendered in place, the tour sat inside the sticky header's z-20 stacking
  // context, so on mobile it showed BEHIND the open nav drawer (Sheet, z-50) and nav-link steps
  // never worked. pointer-events:auto because Radix's modal Sheet sets pointer-events:none on <body>
  // while it is open; NavDrawer also ignores "outside" interactions that land on [data-onboarding-tour].
  return createPortal(
    <div data-onboarding-tour="" className="fixed inset-0 z-[1200]" style={{ pointerEvents: "auto" }}>
      {targetRect && (
        <>
          <div
            aria-hidden="true"
            data-testid="tour-spotlight"
            className="fixed rounded-md pointer-events-none transition-all duration-150"
            style={{
              top:    targetRect.top - SPOTLIGHT_PADDING,
              left:   targetRect.left - SPOTLIGHT_PADDING,
              width:  targetRect.width + SPOTLIGHT_PADDING * 2,
              height: targetRect.height + SPOTLIGHT_PADDING * 2,
              boxShadow: "0 0 0 9999px rgba(0,0,0,0.6)",
            }}
          />
          <TourPopover
            step={step}
            targetRect={targetRect}
            stepIndex={stepIndex}
            totalSteps={steps.length}
            onBack={() => goToStep(stepIndex - 1)}
            onNext={() => goToStep(stepIndex + 1)}
            onSkip={onSkip}
          />
        </>
      )}
    </div>,
    document.body,
  );
}

interface TourPopoverProps {
  step: TourStep;
  targetRect: DOMRect;
  stepIndex: number;
  totalSteps: number;
  onBack: () => void;
  onNext: () => void;
  onSkip: () => void;
}

function TourPopover({ step, targetRect, stepIndex, totalSteps, onBack, onNext, onSkip }: TourPopoverProps) {
  const GAP = 12;
  const POPOVER_WIDTH = 300;
  // Conservative popover height (title + a few lines of body + buttons). Used only to decide when a
  // popover anchored by its top edge would run off the bottom of the screen and must anchor by its
  // bottom edge instead — no measuring pass needed, so there's no first-paint flicker.
  const POPOVER_HEIGHT_ESTIMATE = 240;

  let placement = step.placement ?? defaultPlacement(step);
  if (placement === "bottom" && targetRect.bottom + GAP + POPOVER_HEIGHT_ESTIMATE > window.innerHeight
      && targetRect.top - GAP - POPOVER_HEIGHT_ESTIMATE > 0) {
    placement = "top";
  }

  // Never taller than the screen: a long step at large text scrolls inside the popover instead.
  const style: React.CSSProperties = {
    position: "fixed", width: POPOVER_WIDTH, maxHeight: `calc(100dvh - ${2 * SCREEN_MARGIN}px)`, overflowY: "auto",
  };

  // The placement below works from an estimated height, which is right at ordinary text sizes and wrong by a
  // factor of three at 200% text (the same 300px-wide popover is then about 700px tall). So once it is laid out,
  // measure it and pull it back inside the screen. A layout effect runs before the browser paints: no flicker.
  // Covering the target is the lesser evil; a Next button off the screen ends the tour for that person.
  const popoverRef = useRef<HTMLDivElement>(null);
  useLayoutEffect(() => {
    const el = popoverRef.current;
    if (!el) return;
    el.style.transform = "";
    const rect = el.getBoundingClientRect();
    const shift = shiftIntoView(rect.top, rect.bottom, window.innerHeight);
    if (shift !== 0) el.style.transform = `translateY(${shift}px)`;
  });

  // Side placements: align the popover's top with the target's top, unless that would push the
  // bottom off-screen — then align its bottom with the target's bottom (kept on-screen).
  function anchorSideVertically() {
    if (targetRect.top + POPOVER_HEIGHT_ESTIMATE > window.innerHeight - 8) {
      style.bottom = clamp(window.innerHeight - targetRect.bottom, 8, window.innerHeight - 8);
    } else {
      style.top = clamp(targetRect.top, 8, window.innerHeight - 8);
    }
  }

  // A target taller than the screen (e.g. the Studio hours card on a phone) leaves room neither above
  // nor below it — the popover then sits at the screen edge, over the target, instead of off-screen
  // with its Next button unreachable.
  const maxEdgeOffset = Math.max(8, window.innerHeight - POPOVER_HEIGHT_ESTIMATE - 8);

  switch (placement) {
    case "top":
      style.left   = clamp(targetRect.left, 8, window.innerWidth - POPOVER_WIDTH - 8);
      style.bottom = clamp(window.innerHeight - targetRect.top + GAP, 8, maxEdgeOffset);
      break;
    case "left":
      anchorSideVertically();
      style.right = window.innerWidth - targetRect.left + GAP;
      break;
    case "right":
      anchorSideVertically();
      style.left = targetRect.right + GAP;
      break;
    case "bottom":
    default:
      style.left = clamp(targetRect.left, 8, window.innerWidth - POPOVER_WIDTH - 8);
      style.top  = clamp(targetRect.bottom + GAP, 8, maxEdgeOffset);
      break;
  }

  return (
    <div
      ref={popoverRef}
      role="dialog"
      aria-label={step.title}
      className="rounded-lg border bg-background shadow-lg p-4 space-y-3"
      style={style}
    >
      <div className="flex items-start justify-between gap-2">
        <h3 className="text-sm font-semibold">{step.title}</h3>
        <button
          type="button"
          onClick={onSkip}
          aria-label="Skip tour"
          className="text-muted-foreground hover:text-foreground shrink-0"
        >
          <X className="h-4 w-4" />
        </button>
      </div>
      <p className="text-sm text-muted-foreground">{step.body}</p>
      <div className="flex items-center justify-between pt-1">
        <span className="text-xs text-muted-foreground">{stepIndex + 1} / {totalSteps}</span>
        <div className="flex items-center gap-2">
          {stepIndex > 0 && (
            <Button type="button" variant="outline" size="sm" onClick={onBack}>Back</Button>
          )}
          <Button type="button" size="sm" onClick={onNext}>
            {stepIndex + 1 === totalSteps ? "Done" : "Next"}
          </Button>
        </div>
      </div>
    </div>
  );
}

const NAV_TARGET_SUFFIX = '-nav"]';

// At lg+ the nav links live in a vertical sidebar down the left edge, so a popover below them would
// run off the bottom of the screen for low-down items — open it to the right, over the page content.
// Below lg the drawer is nearly full-width, so the default below-the-target placement still fits.
function defaultPlacement(step: TourStep): NonNullable<TourStep["placement"]> {
  const isNavTarget = step.targetSelector.endsWith(NAV_TARGET_SUFFIX);
  const isDesktop = typeof window.matchMedia === "function" && window.matchMedia("(min-width: 1024px)").matches;
  return isNavTarget && isDesktop ? "right" : "bottom";
}

function clamp(value: number, min: number, max: number): number {
  return Math.min(Math.max(value, min), max);
}
