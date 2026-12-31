import { useState } from "react";
import { useAppSelector } from "@/app/hooks";
import { Loader2, MonitorSmartphone } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription,
  AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { Role } from "@/shared/types/roles";
import { formatRelativeTimeFromNow } from "@/shared/utils/formatRelativeTime";
import {
  useGetMySessionsQuery, useGetTwoStepStatusQuery, useRevokeMySessionMutation, useRevokeOtherSessionsMutation,
  type UserSessionResponse,
} from "../authApi";
import { signedInOn } from "../signedInOn";
import { TURN_ON_ID, TwoStepSection } from "./twoStep/TwoStepSection";
import { TWO_STEP_COPY } from "./twoStep/twoStepCopy";

type Outcome =
  | { kind: "done"; message: string }
  | { kind: "failed"; message: string }
  | null;

/**
 * PB3: the browsers and devices signed in to this account. Each sign-in is its own session, so signing in
 * somewhere else no longer signs this device out; this page is where a device is signed out on purpose.
 *
 * Shows the device (browser and system) and when it was last active. No address and no place: the server keeps
 * only a coarse network prefix and does not send it here.
 */
export function SignedInDevicesPage() {
  const role = useAppSelector((s) => s.auth.role);
  const { data: sessions, isLoading, isError, refetch, isFetching } = useGetMySessionsQuery();
  const { data: twoStep } = useGetTwoStepStatusQuery();
  const [revokeOne] = useRevokeMySessionMutation();
  const [revokeOthers, { isLoading: revokingOthers }] = useRevokeOtherSessionsMutation();
  const [busyId, setBusyId] = useState<string | null>(null);
  const [confirmOthers, setConfirmOthers] = useState(false);
  const [outcome, setOutcome] = useState<Outcome>(null);

  const others = (sessions ?? []).filter((s) => !s.current);
  const hasCurrent = (sessions ?? []).some((s) => s.current);

  async function signOutDevice(session: UserSessionResponse) {
    setOutcome(null);
    setBusyId(session.id);
    try {
      await revokeOne(session.id).unwrap();
      setOutcome({ kind: "done", message: `${session.device} was signed out.` });
    } catch (err) {
      setOutcome({ kind: "failed", message: extractErrorMessage(err, "That device couldn't be signed out. Try again.") });
    } finally {
      setBusyId(null);
    }
  }

  async function signOutOthers() {
    setOutcome(null);
    try {
      const { signedOut } = await revokeOthers().unwrap();
      setOutcome({
        kind: "done",
        message: signedOut === 1 ? "1 other device was signed out." : `${signedOut} other devices were signed out.`,
      });
    } catch (err) {
      setOutcome({ kind: "failed", message: extractErrorMessage(err, "The other devices couldn't be signed out. Try again.") });
    }
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-3 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <MonitorSmartphone className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight">Signed-in devices</h1>
      </header>

      <main className="max-w-xl mx-auto px-4 py-8 space-y-4">
        {twoStep?.isRequired && !twoStep.on && (
          <div role="status" className="space-y-2 rounded-md border border-warning-text/30 bg-warning-text/10 px-3 py-2">
            <p className="text-sm text-warning-text">{TWO_STEP_COPY.required}</p>
            <Button type="button" size="sm" onClick={() => document.getElementById(TURN_ON_ID)?.focus()}>{TWO_STEP_COPY.setUp}</Button>
          </div>
        )}
        <p className="text-sm text-muted-foreground">
          The browsers and devices signed in to your account. If you don&apos;t recognise one, sign it out and change
          your password.
        </p>

        <Card>
          <CardHeader>
            <CardTitle as="h2" className="text-base">Where you&apos;re signed in</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            {isLoading && (
              <p className="flex items-center gap-2 text-sm text-muted-foreground" role="status">
                <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />
                Loading your devices…
              </p>
            )}

            {isError && (
              <div role="alert" className="space-y-2">
                <p className="text-sm text-destructive-text">
                  Your devices couldn&apos;t be loaded. Check your connection and try again.
                </p>
                <Button type="button" variant="outline" size="sm" onClick={() => void refetch()} disabled={isFetching}>
                  Try again
                </Button>
              </div>
            )}

            {sessions && sessions.length === 0 && (
              <p className="text-sm text-muted-foreground">
                No devices to show yet. Sign out and sign in again, and this device will be listed here.
              </p>
            )}

            {sessions && sessions.length > 0 && (
              <ul className="divide-y" aria-label="Signed-in devices">
                {sessions.map((session) => (
                  <li key={session.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 py-3 first:pt-0 last:pb-0">
                    <div className="min-w-0">
                      <p className="text-sm font-medium break-words">
                        {session.device}
                        {session.current && (
                          <span className="ml-2 rounded-full border px-2 py-0.5 text-xs font-normal text-muted-foreground">
                            This device
                          </span>
                        )}
                      </p>
                      <p className="text-xs text-muted-foreground">
                        {session.current ? "Active now" : `Last active ${formatRelativeTimeFromNow(session.lastActiveAt)}`}
                        {" · "}
                        Signed in {signedInOn(session.signedInAt)}
                      </p>
                    </div>
                    {!session.current && (
                      <Button
                        type="button"
                        variant="outline"
                        size="sm"
                        onClick={() => void signOutDevice(session)}
                        disabled={busyId !== null || revokingOthers}
                        aria-label={`Sign out ${session.device}, last active ${formatRelativeTimeFromNow(session.lastActiveAt)}`}
                      >
                        {busyId === session.id && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
                        Sign out
                      </Button>
                    )}
                  </li>
                ))}
              </ul>
            )}

            {sessions && sessions.length > 0 && !hasCurrent && (
              <p className="text-xs text-muted-foreground">
                This device isn&apos;t marked yet. Sign out and sign in again to see it here.
              </p>
            )}
          </CardContent>
        </Card>

        {others.length > 0 && (
          <Button type="button" variant="outline" onClick={() => setConfirmOthers(true)} disabled={revokingOthers || busyId !== null}>
            {revokingOthers && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
            Sign out of all other devices
          </Button>
        )}

        {outcome?.kind === "done" && <p role="status" className="text-sm text-success-text">{outcome.message}</p>}
        {outcome?.kind === "failed" && <p role="alert" className="text-sm text-destructive-text">{outcome.message}</p>}

        <p className="text-xs text-muted-foreground">
          Signing out ends that device&apos;s access at once. Changing your password signs out every other device;
          resetting a forgotten password signs out all of them.
        </p>

        <TwoStepSection mayHaveIt={role === Role.Owner || role === Role.Admin} />
      </main>

      <AlertDialog open={confirmOthers} onOpenChange={setConfirmOthers}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Sign out of all other devices?</AlertDialogTitle>
            <AlertDialogDescription>
              {others.length === 1
                ? "1 other device will have to sign in again. This device stays signed in."
                : `${others.length} other devices will have to sign in again. This device stays signed in.`}
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={() => void signOutOthers()}>Sign out the others</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  );
}
