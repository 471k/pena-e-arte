import { useEffect, useRef, useState } from "react";
import { Button } from "@/shared/components/ui/button";
import { TWO_STEP_COPY } from "./twoStepCopy";
import { useCopy } from "./useCopy";

const COPY = TWO_STEP_COPY.codes;
const FILE_NAME = "tattooos-recovery-codes.txt";

/** Hands the codes over as a text file, made in the browser: nothing is asked from the server again. */
function download(codes: readonly string[]): void {
  const url: string = URL.createObjectURL(new Blob([`${COPY.file}\r\n\r\n${codes.join("\r\n")}\r\n`], { type: "text/plain" }));
  const link = document.createElement("a");
  link.href = url;
  link.download = FILE_NAME;
  link.click();
  URL.revokeObjectURL(url);
}

/** The ten codes, the only time they can be read. "Done" waits for the tick, because there is no way back to them. */
export function RecoveryCodes({ codes, onDone }: { codes: readonly string[]; onDone: () => void }) {
  const [saved, setSaved] = useState(false);
  const { copy, said } = useCopy();
  const titleRef = useRef<HTMLHeadingElement>(null);
  // The code field that had the keyboard is gone. Acceptable useEffect: focus, not data.
  useEffect(() => { titleRef.current?.focus(); }, []);

  return (
    <div className="space-y-4">
      <h3 ref={titleRef} tabIndex={-1} className="font-semibold focus:outline-hidden">{COPY.title}</h3>
      <p className="text-sm text-muted-foreground">{COPY.text}</p>
      <ul aria-label={COPY.list} className="grid gap-x-6 gap-y-1 rounded-md border bg-muted px-4 py-3 font-mono text-sm sm:grid-cols-2">
        {codes.map((code) => <li key={code} className="break-words select-all">{code}</li>)}
      </ul>
      <div className="flex flex-wrap gap-2">
        <Button type="button" variant="outline" size="sm" onClick={() => void copy(codes.join("\n"))}>{COPY.copy}</Button>
        <Button type="button" variant="outline" size="sm" onClick={() => download(codes)}>{COPY.download}</Button>
      </div>
      <p role="status" className="text-sm text-muted-foreground">{said}</p>
      <label className="flex min-h-11 cursor-pointer items-center gap-2.5 text-sm">
        <input
          type="checkbox"
          checked={saved}
          onChange={(event) => setSaved(event.target.checked)}
          className="size-5 shrink-0 cursor-pointer accent-primary focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background"
        />
        {COPY.saved}
      </label>
      <Button type="button" onClick={onDone} disabledReason={saved ? null : COPY.saveFirst}>{COPY.done}</Button>
    </div>
  );
}
