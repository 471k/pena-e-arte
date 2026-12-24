import { cn } from "@/shared/utils/cn";

interface ToggleSwitchProps {
  checked:      boolean;
  onChange:     () => void;
  disabled?:    boolean;
  "aria-label": string;
  /** Id of the text that explains the switch (for example why it is off). */
  "aria-describedby"?: string;
}

export function ToggleSwitch({
  checked,
  onChange,
  disabled = false,
  "aria-label": ariaLabel,
  "aria-describedby": ariaDescribedBy,
}: ToggleSwitchProps) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={ariaLabel}
      aria-describedby={ariaDescribedBy}
      onClick={onChange}
      disabled={disabled}
      className={cn(
        "relative inline-flex h-5 w-9 shrink-0 cursor-pointer items-center rounded-full",
        // S05/2.5.8: the visible track is 36x20; this invisible extension makes the pointer target 40x28, over
        // the 24x24 AA minimum, without changing how it looks. The insets are measured from the PADDING box, inside
        // the 2px border, so -1.5/-1 reach 4px/2px past the visible edge. Kept small enough not to reach a
        // neighbouring row's switch in dense lists (Studio hours stacks them).
        "before:absolute before:-inset-x-1 before:-inset-y-1.5 before:content-['']",
        // 44x44 on a page a client books on (ClientPageLayout), where nothing stands that close to it.
        "in-data-client-page:before:-inset-x-1.5 in-data-client-page:before:-inset-y-3.5",
        "border-2 border-transparent transition-colors focus-visible:outline-hidden",
        "focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2",
        "disabled:pointer-events-none disabled:opacity-50",
        // Forced colors (Windows contrast themes) repaints every background as the page's Canvas and removes the
        // thumb's shadow, so the thumb vanished into its track. The track's transparent border is already forced
        // to the text colour, so its outline survives; the thumb and the on state are drawn in system colours,
        // which forced colors keeps: off = a CanvasText thumb in an outlined track, on = a Highlight track with
        // a HighlightText thumb and a Highlight check, the contrast themes' own convention for a selected control.
        checked ? "bg-primary forced-colors:bg-[Highlight]" : "bg-input",
      )}
    >
      <span
        className={cn(
          "pointer-events-none relative flex h-4 w-4 items-center justify-center",
          "rounded-full bg-background shadow-lg ring-0 transition-transform",
          checked ? "translate-x-4 forced-colors:bg-[HighlightText]" : "translate-x-0 forced-colors:bg-[CanvasText]",
        )}
      >
        {checked && (
          <svg
            viewBox="0 0 8 8"
            className="h-2 w-2 text-link forced-colors:text-[Highlight]"
            aria-hidden="true"
          >
            <path
              d="M1 4l2 2 4-4"
              stroke="currentColor"
              strokeWidth="1.5"
              strokeLinecap="round"
              strokeLinejoin="round"
              fill="none"
            />
          </svg>
        )}
      </span>
    </button>
  );
}
