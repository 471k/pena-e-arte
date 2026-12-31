import { useEffect, useRef, useState } from "react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { useGetTwoStepStatusQuery } from "../../authApi";
import { signedInOn } from "../../signedInOn";
import { TwoStepChange } from "./TwoStepChange";
import { TWO_STEP_COPY as COPY, type TwoStepAction } from "./twoStepCopy";

/** The button that starts it, for the sentence at the top of the page. */
export const TURN_ON_ID = "turn-on-two-step";

/** From here on the page asks for new recovery codes. */
const FEW_CODES = 3;

/**
 * AUTH-SECOND-STEP: one's own two-step sign-in, under the signed-in devices. Everybody's page asks the server, because
 * whoever switched it on keeps it when their role changes. Who can't use it sees nothing, also not an error.
 */
export function TwoStepSection({ mayHaveIt }: { mayHaveIt: boolean }) {
  const { data: status, isError, isFetching, refetch } = useGetTwoStepStatusQuery();
  const [action, setAction] = useState<TwoStepAction | null>(null);
  const [done, setDone] = useState<string | null>(null);
  const doneRef = useRef<HTMLDivElement>(null);
  const opener = useRef<TwoStepAction | null>(null);
  const buttons = useRef<Partial<Record<TwoStepAction, HTMLButtonElement | null>>>({});

  // The step that had the keyboard is gone: it goes to the result, or back to the button. Acceptable useEffect: focus, not data.
  useEffect(() => {
    if (action !== null) return;
    if (done) doneRef.current?.focus();
    else if (opener.current) buttons.current[opener.current]?.focus();
    opener.current = null;
  }, [action, done]);

  if (isError && !status && mayHaveIt) {
    return (
      <Card>
        <CardHeader><CardTitle as="h2" className="text-base">{COPY.title}</CardTitle></CardHeader>
        <CardContent>
          <div role="alert" className="space-y-2">
            <p className="text-sm text-destructive-text">{COPY.loadFailed}</p>
            <Button type="button" variant="outline" size="sm" onClick={() => void refetch()} loading={isFetching}>Try again</Button>
          </div>
        </CardContent>
      </Card>
    );
  }
  if (!status || (!status.isOffered && !status.on)) return null;

  function start(next: TwoStepAction) {
    opener.current = next;
    setDone(null);
    setAction(next);
  }

  const opens = (which: TwoStepAction, primary = false) => (
    <Button
      type="button"
      id={which === "turnOn" ? TURN_ON_ID : undefined}
      wrapLabel
      variant={primary ? "default" : "outline"}
      ref={(button) => { buttons.current[which] = button; }}
      onClick={() => start(which)}
    >
      {which === "turnOn" ? "Turn on" : COPY.actions[which].title}
    </Button>
  );

  return (
    <Card>
      <CardHeader><CardTitle as="h2" className="text-base">{COPY.title}</CardTitle></CardHeader>
      <CardContent className="space-y-4">
        {action ? (
          <TwoStepChange
            action={action}
            needsCode={status.on}
            hasPassword={status.hasPassword}
            isRequired={status.isRequired}
            onEnd={(result) => { setDone(result); setAction(null); }}
          />
        ) : (
          <>
            {done && <StatusMessage ref={doneRef} kind="success">{done}</StatusMessage>}
            <p className="text-sm text-muted-foreground">
              {status.on && status.since ? COPY.on(signedInOn(status.since)) : COPY.off}
            </p>
            {status.on && (status.recoveryCodesLeft > FEW_CODES
              ? <p className="text-sm text-muted-foreground">{COPY.codesLeft(status.recoveryCodesLeft)} {COPY.codesFor}</p>
              : <p className="rounded-md border border-warning-text/30 bg-warning-text/10 px-3 py-2 text-sm text-warning-text">{COPY.codesLeft(status.recoveryCodesLeft)} {COPY.fewCodes}</p>
            )}
            <div className="flex flex-wrap gap-2">
              {!status.on && opens("turnOn", true)}
              {status.on && opens("newPhone")}
              {status.on && opens("newCodes")}
              {status.canTurnOff && opens("turnOff")}
            </div>
          </>
        )}
      </CardContent>
    </Card>
  );
}
