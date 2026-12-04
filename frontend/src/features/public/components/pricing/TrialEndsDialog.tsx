import type { ReactElement } from "react";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/shared/components/ui/dialog";
import { TRIAL_ENDS_POINTS, TRIAL_ENDS_TITLE, TRIAL_ENDS_INTRO } from "../../pricingCopy";

interface TrialEndsDialogProps {
  /** The element that opens it (a button). Radix returns focus to it on close. */
  trigger: ReactElement;
}

// "What happens after the trial": you move to Free, nothing is charged, your data stays (D11 / D12). It never
// mentions a card or a charge. Opened from the trial card and from the small print, each with its own trigger, so
// focus goes back to whichever opened it.
export function TrialEndsDialog({ trigger }: TrialEndsDialogProps) {
  return (
    <Dialog>
      <DialogTrigger asChild>{trigger}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{TRIAL_ENDS_TITLE}</DialogTitle>
          <DialogDescription>{TRIAL_ENDS_INTRO}</DialogDescription>
        </DialogHeader>
        <ul className="list-disc space-y-2 pl-5 text-sm">
          {TRIAL_ENDS_POINTS.map((point) => (
            <li key={point}>{point}</li>
          ))}
        </ul>
      </DialogContent>
    </Dialog>
  );
}
