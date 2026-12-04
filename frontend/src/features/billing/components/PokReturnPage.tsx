import { useEffect, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { CheckCircle, Clock, Info, Loader2, XCircle } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { billingApi, useFinalizePokCheckoutQuery, useGetSubscriptionQuery } from "../billingApi";
import { clearPokCardUpdateFlag, readPokCardUpdateFlag } from "../pokCardUpdate";

/** How often the page asks whether POK has confirmed the payment, and when it stops asking. */
export const POK_RETURN_POLL_MS = 5_000;
export const POK_RETURN_GIVE_UP_MS = 60_000;

/**
 * W1 S2: where POK sends the owner after its secure payment page (`?subscriptionId=…`, plus `failed=1` from the
 * plan's fail URL). The id is only a hint: the server checks it against the studio's own checkout and asks POK.
 * Polls every 5 s while POK says "pending", for at most 60 s; then explains that it can take a few minutes.
 * <p>W1 S3: POK sends the owner to the same URL after changing the card. The Billing page sets a sessionStorage flag
 * before it leaves for POK's card page; with the flag, this page skips the checkout check and shows the card outcome
 * from the subscription (updated / saved while past due / not changed), then clears the flag.</p>
 */
export function PokReturnPage({
  pollMs = POK_RETURN_POLL_MS,
  giveUpMs = POK_RETURN_GIVE_UP_MS,
}: {
  /** Overridable for tests only. */
  pollMs?: number;
  giveUpMs?: number;
} = {}) {
  useDocumentMeta({ title: "Confirming your payment — TattooOS", canonical: "/billing/pok-return" });

  const [params] = useSearchParams();
  const subscriptionId = params.get("subscriptionId");
  const failedRedirect = params.get("failed") === "1";
  // Captured once, at mount: compared with each response's timestamp, so no clock is read while rendering.
  const [startedAt] = useState(() => Date.now());

  // Read once at mount (a pure read), cleared after the first render so it applies to this one return only.
  const [cardUpdate] = useState(readPokCardUpdateFlag);
  useEffect(() => {
    if (cardUpdate) clearPokCardUpdateFlag();
  }, [cardUpdate]);

  const skip = !subscriptionId || failedRedirect || cardUpdate;
  const arg = { subscriptionId: subscriptionId ?? "" };

  // Read the last answer first (no fetch), to decide whether to keep polling.
  const last = billingApi.endpoints.finalizePokCheckout.useQueryState(arg, { skip });
  const timedOut = last.fulfilledTimeStamp !== undefined && last.fulfilledTimeStamp - startedAt >= giveUpMs;
  const keepPolling = !skip && !timedOut && !last.isError && (last.data === undefined || last.data.status === "pending");

  const { data, error, isError, isFetching, refetch } = useFinalizePokCheckoutQuery(arg, {
    skip,
    pollingInterval: keepPolling ? pollMs : 0,
  });
  // 404: the id isn't this studio's own checkout (another studio's link, or an old one). Retrying can't help.
  const notFound = isError && typeof error === "object" && error !== null && "status" in error && error.status === 404;

  if (cardUpdate) return <CardUpdateOutcome failed={failedRedirect} />;

  return (
    <main className="max-w-lg mx-auto px-4 py-12">
      <Card>
        <CardContent className="p-6 space-y-4 text-sm" aria-live="polite">
          {(!subscriptionId && !failedRedirect) || notFound ? (
            <Outcome icon={<XCircle className="h-6 w-6 text-destructive-text" />} title="We couldn't find that payment">
              <p className="text-muted-foreground">Open Billing to see your plan.</p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : failedRedirect || data?.status === "failed" ? (
            <Outcome icon={<XCircle className="h-6 w-6 text-destructive-text" />} title="Payment wasn't completed">
              <p className="text-muted-foreground">
                Nothing was charged for a plan. You can choose a plan and try again.
              </p>
              <Button asChild><Link to="/billing/subscribe">Back to plans</Link></Button>
            </Outcome>
          ) : data?.status === "current" ? (
            <Outcome icon={<Info className="h-6 w-6 text-muted-foreground" />} title="Your plan is already set up">
              <p className="text-muted-foreground">
                This link is from an earlier payment. Billing shows where your plan stands and what to do next.
              </p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : data?.status === "active" ? (
            <Outcome icon={<CheckCircle className="h-6 w-6 text-success-text" />} title="You're all set">
              <p className="text-muted-foreground">Your payment went through and your plan is active.</p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : isError ? (
            <Outcome icon={<XCircle className="h-6 w-6 text-destructive-text" />} title="We couldn't check your payment">
              <p className="text-muted-foreground">
                If you paid, your plan still activates: POK tells us directly. Try again, or check Billing in a few minutes.
              </p>
              <div className="flex gap-2">
                <Button onClick={() => refetch()} disabled={isFetching}>Try again</Button>
                <Button variant="outline" asChild><Link to="/billing">Go to Billing</Link></Button>
              </div>
            </Outcome>
          ) : timedOut ? (
            <Outcome icon={<Clock className="h-6 w-6 text-muted-foreground" />} title="This can take a few minutes">
              <p className="text-muted-foreground">
                POK hasn't confirmed your payment yet. Your plan switches on as soon as it does: refresh the Billing
                page in a few minutes.
              </p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : (
            <Outcome icon={<Loader2 className="h-6 w-6 animate-spin text-muted-foreground" />} title="We're confirming your payment">
              <p className="text-muted-foreground">This usually takes a few seconds. Please keep this page open.</p>
            </Outcome>
          )}
        </CardContent>
      </Card>
    </main>
  );
}

function CardUpdateOutcome({ failed }: { failed: boolean }) {
  const { data: sub, isLoading, isError, refetch, isFetching } =
    useGetSubscriptionQuery(undefined, { skip: failed, refetchOnMountOrArgChange: true });

  return (
    <main className="max-w-lg mx-auto px-4 py-12">
      <Card>
        <CardContent className="p-6 space-y-4 text-sm" aria-live="polite">
          {failed ? (
            <Outcome icon={<XCircle className="h-6 w-6 text-destructive-text" />} title="Your card wasn't changed">
              <p className="text-muted-foreground">Your current card stays on file. You can try again from Billing.</p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : isLoading ? (
            <Outcome icon={<Loader2 className="h-6 w-6 animate-spin text-muted-foreground" />} title="Checking your card">
              <p className="text-muted-foreground">One moment.</p>
            </Outcome>
          ) : isError || !sub ? (
            <Outcome icon={<XCircle className="h-6 w-6 text-destructive-text" />} title="We couldn't check your subscription">
              <p className="text-muted-foreground">If you saved a new card on POK's page, it's on file. Check Billing to see your plan.</p>
              <div className="flex gap-2">
                <Button onClick={() => refetch()} disabled={isFetching}>Try again</Button>
                <Button variant="outline" asChild><Link to="/billing">Go to Billing</Link></Button>
              </div>
            </Outcome>
          ) : sub.status === "PastDue" ? (
            <Outcome icon={<CheckCircle className="h-6 w-6 text-success-text" />} title="Card saved">
              <p className="text-muted-foreground">You can retry the payment from Billing.</p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          ) : (
            <Outcome icon={<CheckCircle className="h-6 w-6 text-success-text" />} title="Your card is updated">
              <p className="text-muted-foreground">Your next payments use the new card.</p>
              <Button asChild><Link to="/billing">Go to Billing</Link></Button>
            </Outcome>
          )}
        </CardContent>
      </Card>
    </main>
  );
}

function Outcome({ icon, title, children }: { icon: React.ReactNode; title: string; children: React.ReactNode }) {
  return (
    <div className="space-y-3">
      <div className="flex items-center gap-3">
        {icon}
        <h1 className="text-lg font-semibold">{title}</h1>
      </div>
      {children}
    </div>
  );
}
