import { useState } from "react";
import { AlertTriangle, CheckCircle2, Loader2 } from "lucide-react";
import { toast } from "sonner";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { Button } from "@/shared/components/ui/button";
import { useMoveFilesToPrivateStorageMutation } from "@/features/platform/platformApi";
import type { StorageMoveResponse, StorageMoveStep } from "@/features/platform/platform.types";

const STEPS: { step: StorageMoveStep; title: string; description: string }[] = [
  {
    step: 1,
    title: "Client files",
    description: "Consent PDFs, intake files, tattoo photos, booking photos and conduct-report attachments.",
  },
  {
    step: 2,
    title: "Designs, feedback and reports",
    description: "Design revisions, feedback attachments and industry reports.",
  },
];

const files = (n: number): string => `${n} file${n === 1 ? "" : "s"}`;

/** What a run found or did, in one sentence. Counts only: the API sends nothing else. */
function summary(r: StorageMoveResponse): string {
  const missing = r.missing > 0 ? ` ${files(r.missing)} can't be found in storage; their records stay as they are.` : "";
  if (r.mode === "DryRun") {
    const toMove = r.files - r.missing;
    return toMove === 0
      ? `Nothing to move.${missing}`
      : `${files(toMove)} to move, named by ${r.rowsUpdated} record${r.rowsUpdated === 1 ? "" : "s"}.${missing}`;
  }
  return `${files(r.copied + r.alreadyCopied)} moved and checked, ${r.publicCopiesDeleted} public cop${r.publicCopiesDeleted === 1 ? "y" : "ies"} deleted.${missing}`;
}

interface MoveStepProps {
  step:        StorageMoveStep;
  title:       string;
  description: string;
  onMoved:     () => void;
}

/** Check first, then Move: the move stays unavailable until this page has shown what it would do. */
function MoveStep({ step, title, description, onMoved }: MoveStepProps) {
  const [run, { isLoading }] = useMoveFilesToPrivateStorageMutation();
  const [result, setResult] = useState<StorageMoveResponse | null>(null);
  const [confirming, setConfirming] = useState(false);

  const canMove = result?.mode === "DryRun" && result.stoppedBecause === null && result.files > result.missing;

  async function handle(mode: "DryRun" | "Move") {
    setConfirming(false);
    try {
      const response = await run({ step, mode }).unwrap();
      setResult(response);
      if (mode === "Move") onMoved();
    } catch (err) {
      setResult(null);
      toast.error(extractErrorMessage(err, mode === "Move" ? "The move failed. Run Check to see what is left." : "The check failed"));
    }
  }

  return (
    <li className="space-y-2">
      <div className="flex items-start justify-between gap-3 flex-wrap">
        <div className="min-w-[min(8rem,100%)] flex-1">
          <p className="text-sm font-medium">{title}</p>
          <p className="text-xs text-muted-foreground mt-0.5">{description}</p>
        </div>
        {confirming ? (
          <div className="flex items-center gap-2" role="group" aria-label={`Confirm: move ${title}`}>
            <span className="text-xs text-muted-foreground">This moves the files and deletes their public copies. Move now?</span>
            <Button size="sm" className="h-7 text-xs" onClick={() => void handle("Move")}>Confirm</Button>
            <Button size="sm" variant="outline" className="h-7 text-xs" onClick={() => setConfirming(false)}>Cancel</Button>
          </div>
        ) : (
          <div className="flex items-center gap-2">
            <Button
              size="sm" variant="outline" className="h-7 text-xs gap-1" disabled={isLoading}
              onClick={() => void handle("DryRun")} aria-label={`Check: ${title}`}
            >
              {isLoading && <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />}
              {isLoading ? "Running…" : "Check"}
            </Button>
            {canMove && (
              <Button
                size="sm" className="h-7 text-xs" disabled={isLoading}
                onClick={() => setConfirming(true)} aria-label={`Move: ${title}`}
              >
                Move
              </Button>
            )}
          </div>
        )}
      </div>
      {result && (result.stoppedBecause === null ? (
        <p role="status" className="flex items-start gap-1.5 text-xs text-emerald-700 dark:text-emerald-400">
          <CheckCircle2 className="h-3.5 w-3.5 mt-0.5 shrink-0" aria-hidden="true" />
          <span>{summary(result)}</span>
        </p>
      ) : (
        <p role="alert" className="flex items-start gap-1.5 text-xs text-destructive">
          <AlertTriangle className="h-3.5 w-3.5 mt-0.5 shrink-0" aria-hidden="true" />
          <span>Stopped: {result.stoppedBecause}</span>
        </p>
      ))}
    </li>
  );
}

/** RUN10: moves files uploaded before private storage existed. Undoing it is a runbook step, not a button. */
export function PrivateStorageMoveSection({ onMoved }: { onMoved: () => void }) {
  return (
    <section aria-labelledby="private-storage-heading" className="border-t pt-4 space-y-3">
      <div>
        <h4 id="private-storage-heading" className="text-sm font-medium">Private file storage</h4>
        <p className="text-xs text-muted-foreground mt-0.5">
          Moves older client files to private storage, where they open only through links that expire. Check first, then
          move. Safe to run again.
        </p>
      </div>
      <ul className="space-y-5">
        {STEPS.map((s) => <MoveStep key={s.step} {...s} onMoved={onMoved} />)}
      </ul>
    </section>
  );
}
