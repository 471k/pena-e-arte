import { useCallback, useState, type ReactElement } from "react";
import { MailCheck } from "lucide-react";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription, AlertDialogFooter, AlertDialogHeader,
  AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { StatusMessage, type StatusMessageKind } from "@/shared/components/ui/status-message";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetPolicyNoticeProgressQuery, useSendPolicyNoticeAgainMutation } from "../platformApi";
import type { PolicyNoticeProgress } from "../platform.types";

/** A date in Tirana as the server sends it ("2027-01-05"), never shifted to the browser's day. */
const day = (date: string): string =>
  new Date(`${date}T00:00:00Z`).toLocaleDateString("en-GB", { day: "numeric", month: "long", year: "numeric", timeZone: "UTC" });
/** A moment, as the clock in Tirana shows it. */
const moment = (iso: string | null): string =>
  iso === null ? "Not yet" : new Date(iso).toLocaleString("en-GB", {
    day: "numeric", month: "long", year: "numeric", hour: "2-digit", minute: "2-digit", timeZone: "Europe/Tirane",
  });
const accounts = (n: number): string => `${n} ${n === 1 ? "account" : "accounts"}`;

function stateLine(notice: PolicyNoticeProgress): { kind: StatusMessageKind; text: string } {
  const unsent: number = notice.waiting + notice.failed;
  switch (notice.state) {
    case "Off":
      return { kind: "info", text: `Not switched on. If the first emails go out tomorrow, the policy can change on ${day(notice.earliestEffectiveDate)} at the earliest.` };
    case "TooLate":
      return { kind: "error", text: `The date is too early for ${accounts(notice.openAccounts)} at ${notice.maxEmailsPerDay} a day. Nothing was sent. Earliest date: ${day(notice.earliestEffectiveDate)}.` };
    case "Sending":
      return { kind: "wait", text: `${notice.sent} of ${notice.sent + unsent} sent.` };
    case "AllSent":
      return { kind: "success", text: `Everyone has the email. The policy can change on ${notice.effectiveDate ? day(notice.effectiveDate) : "its date"}.` };
    case "Incomplete":
      return { kind: "error", text: `${accounts(unsent)} didn't get the email before the deadline.` };
  }
}

/** How far the notice before a legal text changes is: counts only, no person. The one thing to click is "Send again", for emails
 *  whose tries are used up (PRIVACY-NOTICE, NOTICE-SEND-AGAIN). */
export function PolicyNoticesPage(): ReactElement {
  useDocumentMeta({ title: "Policy notices — Platform Admin", canonical: "/platform/policy-notices" });
  const { data, isError, refetch } = useGetPolicyNoticeProgressQuery();

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <MailCheck className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight">Policy notices</h1>
      </header>
      <main className="max-w-4xl mx-auto px-4 py-4 space-y-4">
        <p className="text-sm text-muted-foreground">
          Before the Privacy Policy changes, everyone with an account gets an email and a notice in the app. This page shows how far that
          is. Dates and times are in Europe/Tirane.
        </p>
        {isError ? (
          <div className="flex flex-col items-center gap-3 py-16">
            <p role="alert" className="text-sm text-destructive-text">The figures didn&apos;t load.</p>
            <Button size="sm" variant="outline" className="min-h-10" onClick={() => refetch()}>Try again</Button>
          </div>
        ) : data ? (
          <Progress notice={data} />
        ) : (
          <div className="space-y-2" aria-busy="true">{[1, 2, 3, 4].map((i) => <Skeleton key={i} className="h-10 w-full" />)}</div>
        )}
      </main>
    </div>
  );
}

/** Gives emails whose three tries are used up their tries back. It only appears while that still helps. */
function SendAgain({ notice }: { notice: PolicyNoticeProgress }): ReactElement | null {
  const [asking, setAsking] = useState(false);
  const [sendAgain, { data: done, error, isLoading }] = useSendPolicyNoticeAgainMutation();
  // The button that was clicked is gone once the figures are back, so the keyboard goes to the answer.
  const focusOnMount = useCallback((el: HTMLDivElement | null) => el?.focus(), []);

  const sending: boolean = notice.state === "Sending";
  const canSend: boolean = sending && notice.emailsEnabled && notice.givenUp > 0;
  const one: boolean = notice.givenUp === 1;

  return (
    <>
      {error && notice.state !== "AllSent" ? (
        <StatusMessage ref={focusOnMount} kind="error">
          {extractErrorMessage(error, "That didn't work. Try again in a moment.")}
        </StatusMessage>
      ) : done && sending ? (
        <StatusMessage ref={focusOnMount} kind="success">
          {done.accounts > 0 ? `${accounts(done.accounts)} will be tried again.` : "No account needs another try any more."}
        </StatusMessage>
      ) : null}

      {canSend && (
        <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
          <p className="text-sm">{accounts(notice.givenUp)} used up {one ? "its" : "their"} three tries.</p>
          <Button size="sm" variant="outline" className="min-h-11" loading={isLoading} onClick={() => setAsking(true)}>
            Send again
          </Button>
        </div>
      )}

      <AlertDialog open={asking} onOpenChange={setAsking}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Send the email again to {accounts(notice.givenUp)}?</AlertDialogTitle>
            <AlertDialogDescription>
              {one ? "It's" : "They're"} tried again within ten minutes, up to three times.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={() => void sendAgain()}>Send again</AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </>
  );
}

function Progress({ notice }: { notice: PolicyNoticeProgress }): ReactElement {
  const { kind, text } = stateLine(notice);
  const isOn: boolean = notice.effectiveDate !== null;
  const facts: ReadonlyArray<[label: string, value: string | number]> = [
    ["Accounts that can sign in", notice.openAccounts],
    ["Emails sent", notice.sent],
    ["Waiting", notice.waiting],
    ["Failed", notice.failed],
    ["No email needed", notice.notNeeded],
    ["Closed the notice in the app", notice.dismissed],
    ["The policy changes on", isOn ? day(notice.effectiveDate!) : "No date yet"],
    ["Emails go out until", isOn ? moment(notice.emailDeadlineUtc) : "No date yet"],
    ["Emails are switched", notice.emailsEnabled ? "On" : "Off"],
    ["First email", moment(notice.firstSentAt)],
    ["Last email", moment(notice.lastSentAt)],
    ["Emails a day, at most", notice.maxEmailsPerDay],
  ];

  return (
    <>
      <StatusMessage kind={kind}>{text}</StatusMessage>
      <SendAgain notice={notice} />
      <dl className="grid gap-x-6 rounded-md border px-4 text-sm sm:grid-cols-2">
        {facts.map(([label, value]) => (
          <div key={label} className="flex flex-wrap items-baseline justify-between gap-x-4 border-b py-2.5 last:border-b-0 sm:nth-last-2:border-b-0">
            <dt className="text-muted-foreground">{label}</dt>
            <dd className="font-medium tabular-nums">{value}</dd>
          </div>
        ))}
      </dl>
    </>
  );
}
