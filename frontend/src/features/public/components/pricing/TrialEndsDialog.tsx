import type { ReactElement } from "react";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
  DialogTrigger,
} from "@/shared/components/ui/dialog";
import { TRIAL_ENDS_POINTS, TRIAL_ENDS_TITLE, trialEndsIntro } from "../../pricingCopy";

interface TrialEndsDialogProps {
  /** The trial length, from the catalogue (trialDaysFrom). */
  days: number;
  /** The element that opens it (a button). Radix returns focus to it on close. */
  trigger: ReactElement;
}

// "What happens after the trial": when it ends you move to Free and nothing is charged, and your data stays
// (D11 / D12). It never mentions a card or a charge. Opened from the trial card and from the small print, each with its own trigger, so
// focus goes back to whichever opened it.
export function TrialEndsDialog({ days, trigger }: TrialEndsDialogProps) {
  return (
    <Dialog>
      <DialogTrigger asChild>{trigger}</DialogTrigger>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>{TRIAL_ENDS_TITLE}</DialogTitle>
          <DialogDescription>{trialEndsIntro(days)}</DialogDescription>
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
