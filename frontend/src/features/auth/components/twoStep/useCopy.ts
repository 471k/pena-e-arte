import { useState } from "react";
import { TWO_STEP_COPY } from "./twoStepCopy";

/** Copies a text and says whether it worked: without https, or refused by the browser, there is no clipboard. */
export function useCopy(): { copy: (text: string) => Promise<void>; said: string } {
  const [said, setSaid] = useState("");

  async function copy(text: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      setSaid(TWO_STEP_COPY.copied);
    } catch {
      setSaid(TWO_STEP_COPY.notCopied);
    }
  }

  return { copy, said };
}
