import { useEffect, useRef, useState, type FormEvent } from "react";
import { signedInOn } from "@/features/auth/signedInOn";
import type { OwnerTwoStepResponse } from "@/features/platform/platform.types";
import { useTurnOffOwnerTwoStepMutation } from "@/features/platform/platformApi";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";

const MIN_REASON = 5;

interface OwnerTwoStepProps {
  studioId: string;
  state: OwnerTwoStepResponse;
  onTurnedOff: () => void;
}

/**
 * AUTH-SECOND-STEP: whether the owner signs in with a code, and the way back in for an owner who lost the phone and the
 * recovery codes. It takes a reason, and the owner gets an email at once. TODO(marketing): the words.
 */
export function OwnerTwoStep({ studioId, state, onTurnedOff }: OwnerTwoStepProps) {
  const [turnOff, { isLoading }] = useTurnOffOwnerTwoStepMutation();
  const [asking, setAsking] = useState(false);
  const [reason, setReason] = useState("");
  const [problem, setProblem] = useState<string | null>(null);
  const line = useRef<HTMLParagraphElement>(null);
  const opener = useRef<HTMLButtonElement>(null);
  const field = useRef<HTMLInputElement>(null);
  const wasAsking = useRef(false);

  // The form with the keyboard comes and goes: into the field, and back to the button, or to the line when that is gone too.
  // Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (asking) field.current?.focus();
    else if (wasAsking.current) (opener.current ?? line.current)?.focus();
    wasAsking.current = asking;
  }, [asking]);

  function close() {
    setAsking(false);
    setReason("");
    setProblem(null);
  }

  async function submit(event: FormEvent) {
    event.preventDefault();
    if (isLoading) return;
    if (reason.trim().length < MIN_REASON) {
      setProblem(`Say why, in at least ${MIN_REASON} characters.`);
      field.current?.focus();
      return;
    }
    setProblem(null);
    try {
      await turnOff({ studioId, reason: reason.trim() }).unwrap();
      onTurnedOff();
      close();
    } catch (err) {
      // The reason stays as typed.
      setProblem(extractErrorMessage(err, "It couldn't be switched off. Try again."));
      field.current?.focus();
    }
  }

  return (
    <div className="space-y-2 pt-1 text-xs">
      <p ref={line} tabIndex={-1} className="focus:outline-hidden">
        <span className="text-muted-foreground">Two-step sign-in:</span>{" "}
        {state.on ? (state.since ? `on since ${signedInOn(state.since)}` : "on") : "off"}
      </p>
      {state.on && !state.canTurnOff && (
        <p className="text-muted-foreground">This owner is a platform admin too, so it can&apos;t be switched off here.</p>
      )}
      {state.canTurnOff && !asking && (
        <Button ref={opener} type="button" size="sm" variant="outline" wrapLabel className="text-xs" onClick={() => setAsking(true)}>
          Switch off for the owner
        </Button>
      )}
      {asking && (
        <form onSubmit={(event) => void submit(event)} noValidate className="space-y-2 border-y py-2">
          <p className="font-medium">Switch off two-step sign-in for the owner?</p>
          <p className="text-muted-foreground">
            Only when you&apos;re sure the owner is asking: call the studio&apos;s number, an email isn&apos;t enough. After this,
            the password or Google alone is enough to sign in. The owner gets an email at once.
          </p>
          <div className="space-y-1">
            <Label htmlFor="owner-two-step-reason" className="text-xs">Reason</Label>
            <Input
              ref={field}
              id="owner-two-step-reason"
              value={reason}
              maxLength={500}
              readOnly={isLoading}
              onChange={(e) => setReason(e.target.value)}
              aria-invalid={problem !== null}
              aria-describedby="owner-two-step-hint"
              className="h-8 text-xs"
            />
            <p id="owner-two-step-hint" className="text-muted-foreground">It goes into the audit log. No names or phone numbers.</p>
          </div>
          {problem && <p role="alert" className="text-destructive-text">{problem}</p>}
          <div className="flex flex-wrap gap-2">
            <Button type="submit" size="sm" variant="destructive" wrapLabel className="text-xs" loading={isLoading}>Switch off</Button>
            <Button type="button" size="sm" variant="ghost" wrapLabel className="text-xs" disabled={isLoading} onClick={close}>Cancel</Button>
          </div>
        </form>
      )}
    </div>
  );
}
