import { useId, useState } from "react";
import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/shared/components/ui/tabs";
import {
  useGetFailedRefundsQuery, useGetPlatformStatsQuery, useGetRefundsQuery, useMarkRefundPaidMutation,
} from "@/features/platform/platformApi";
import type { RecentRefundResponse, RefundTab, SubscriptionRefundListItem } from "@/features/platform/platform.types";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { formatUtc, nextActionFor, refundAmount, refundsToPaySummary } from "./subscriptionConsequences";
import { describeLoadError } from "./describeLoadError";
import { AUDIT_ACTIONS } from "./receipts";

const STATUS_PILL: Record<RecentRefundResponse["status"], string> = {
  Failed:    "bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-300",
  Succeeded: "bg-green-100 text-green-800 dark:bg-green-900/30 dark:text-green-300",
  Pending:   "bg-amber-100 text-amber-800 dark:bg-amber-900/30 dark:text-amber-300",
};

/**
 * The studio page's recent refunds (A6 + D07). A failed one shows its reason, when it failed, the invoice and the next
 * action as text: the reason used to be a hover-only tooltip, out of reach by keyboard or touch.
 */
export function RecentRefundsList({ refunds }: { refunds: RecentRefundResponse[] }) {
  if (refunds.length === 0) return null;
  return (
    <div className="border-t pt-3 space-y-2">
      <p className="text-[11px] text-muted-foreground font-medium uppercase">Recent refunds</p>
      <ul className="space-y-2">
        {refunds.map((refund, i) => (
          <li key={`${refund.invoiceReference}-${i}`} className="text-xs space-y-1">
            <div className="flex items-center justify-between gap-2">
              <span className="tabular-nums">
                {refundAmount(refund.amount, refund.currency)} · {formatUtc(refund.createdAt)}
              </span>
              <span className={`px-1.5 py-0.5 rounded-full text-[10px] font-medium shrink-0 ${STATUS_PILL[refund.status]}`}>
                {refund.status}
              </span>
            </div>
            {refund.status === "Failed" && (
              <div className="rounded-md border border-destructive/30 px-2 py-1.5 space-y-0.5">
                <p>
                  <span className="font-medium">Failed {formatUtc(refund.updatedAt ?? refund.createdAt)}:</span>{" "}
                  {refund.failureReason ?? "Stripe gave no reason."}
                </p>
                <p className="text-muted-foreground">Invoice {refund.invoiceReference}</p>
                <p className="text-muted-foreground">{nextActionFor(refund.reachedStripe, refund.invoiceReference)}</p>
              </div>
            )}
          </li>
        ))}
      </ul>
    </div>
  );
}

/**
 * Failed refunds across every studio (D07): what failed, when, against which invoice, for which studio, why, and what
 * to do next. Before this, finding a failure meant already knowing which studio's page to open.
 */
export function FailedRefundsCard() {
  return (
    <Card>
      <CardHeader className="pb-2">
        <CardTitle className="text-sm font-medium">Failed refunds</CardTitle>
      </CardHeader>
      <CardContent className="space-y-2">
        <FailedRefundsList />
      </CardContent>
    </Card>
  );
}

function FailedRefundsList() {
  const { data, isLoading, isError, error, refetch, isFetching } = useGetFailedRefundsQuery();

  return (
    <>
        {isLoading ? (
          <div role="status" aria-label="Loading failed refunds" className="space-y-2">
            <Skeleton className="h-10 w-full" />
            <Skeleton className="h-10 w-full" />
          </div>
        ) : isError || !data ? (
          // Never "no failed refunds" when the real answer is "couldn't check" (D02's rule, applied here).
          <div className="space-y-1">
            <p role="alert" className="text-xs text-destructive-text">
              {describeLoadError(error, "list of failed refunds").message}
            </p>
            {describeLoadError(error, "list of failed refunds").retryable && (
              <Button size="sm" variant="outline" className="h-7 px-2 text-xs" disabled={isFetching} onClick={() => void refetch()}>
                Try again
              </Button>
            )}
          </div>
        ) : data.items.length === 0 ? (
          <p className="text-xs text-muted-foreground">No failed refunds. Every refund sent so far went through or is still on its way.</p>
        ) : (
          <>
            {data.totalCount > data.items.length && (
              <p className="text-xs text-muted-foreground">
                Showing the newest {data.items.length} of {data.totalCount} failed refunds.
              </p>
            )}
            <ul className="divide-y">
              {data.items.map((refund) => (
                <li key={refund.id} className="py-2 first:pt-0 last:pb-0 text-xs space-y-0.5">
                  <div className="flex items-center justify-between gap-2">
                    <Link to={`/platform/studios/${refund.studioId}`} className="font-medium text-link hover:underline">
                      {refund.studioName}
                    </Link>
                    <span className="tabular-nums font-medium">{refundAmount(refund.amount, refund.currency)}</span>
                  </div>
                  <p>
                    Failed {formatUtc(refund.failedAt)}: {refund.failureReason ?? "Stripe gave no reason."}
                  </p>
                  <p className="text-muted-foreground">
                    Invoice {refund.invoiceReference} · issued {formatUtc(refund.createdAt)}
                  </p>
                  <p className="text-muted-foreground">{nextActionFor(refund.reachedStripe, refund.invoiceReference)}</p>
                </li>
              ))}
            </ul>
          </>
        )}
    </>
  );
}

// ── W1 S4b: refunds owed by bank transfer ──────────────────────────────────────

function formatDay(iso: string): string {
  return new Date(iso).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" });
}

/**
 * W1 S4b: refunds across studios. "To pay": refunds TattooOS owes by bank transfer after a card plan through POK was
 * cancelled (POK refunds nothing), oldest first, each due within 14 days (Terms 8(f)); "Mark as paid" records the
 * transfer's reference. "Paid": the last 90 days. "Failed": Stripe refunds that didn't go through (D07).
 */
export function RefundsCard() {
  const { data: stats } = useGetPlatformStatsQuery();
  const [tab, setTab] = useState<RefundTab | "Failed">("ToPay");

  return (
    <Card>
      <CardHeader className="pb-2">
        <CardTitle className="text-sm font-medium">Refunds</CardTitle>
        <p className="text-xs text-muted-foreground" data-testid="refunds-to-pay-summary">
          {refundsToPaySummary(stats?.refundsOwedCount, stats?.refundsOwedOldestDays)}
        </p>
      </CardHeader>
      <CardContent className="space-y-2">
        <Tabs value={tab} onValueChange={(value) => setTab(value as RefundTab | "Failed")}>
          <TabsList className="h-8">
            <TabsTrigger value="ToPay" className="text-xs">To pay</TabsTrigger>
            <TabsTrigger value="Paid" className="text-xs">Paid</TabsTrigger>
            <TabsTrigger value="Failed" className="text-xs">Failed</TabsTrigger>
          </TabsList>
          <TabsContent value="ToPay" className="pt-2"><BankTransferRefundList tab="ToPay" /></TabsContent>
          <TabsContent value="Paid" className="pt-2"><BankTransferRefundList tab="Paid" /></TabsContent>
          <TabsContent value="Failed" className="pt-2 space-y-2"><FailedRefundsList /></TabsContent>
        </Tabs>
      </CardContent>
    </Card>
  );
}

function BankTransferRefundList({ tab }: { tab: RefundTab }) {
  const { data, isLoading, isError, error, refetch, isFetching, fulfilledTimeStamp } = useGetRefundsQuery(tab);
  const what = tab === "ToPay" ? "list of refunds to pay" : "list of paid refunds";

  if (isLoading) {
    return (
      <div role="status" aria-label={`Loading the ${what}`} className="space-y-2">
        <Skeleton className="h-10 w-full" />
      </div>
    );
  }
  if (isError || !data) {
    const described = describeLoadError(error, what);
    return (
      <div className="space-y-1">
        <p role="alert" className="text-xs text-destructive-text">{described.message}</p>
        {described.retryable && (
          <Button size="sm" variant="outline" className="h-7 px-2 text-xs" disabled={isFetching} onClick={() => void refetch()}>
            Try again
          </Button>
        )}
      </div>
    );
  }
  if (data.items.length === 0) {
    return (
      <p className="text-xs text-muted-foreground">
        {tab === "ToPay" ? "No refunds to pay." : "No refunds marked paid in the last 90 days."}
      </p>
    );
  }
  return (
    <>
      {data.totalCount > data.items.length && (
        <p className="text-xs text-muted-foreground">Showing {data.items.length} of {data.totalCount}.</p>
      )}
      <ul className="divide-y">
        {data.items.map((refund) => (
          <li key={refund.id} className="py-2 first:pt-0 last:pb-0 text-xs space-y-1">
            {tab === "ToPay" ? <OwedRefundRow refund={refund} asOf={fulfilledTimeStamp ?? 0} /> : <PaidRefundRow refund={refund} />}
          </li>
        ))}
      </ul>
    </>
  );
}

function RefundHeading({ refund }: { refund: SubscriptionRefundListItem }) {
  return (
    <div className="flex items-center justify-between gap-2">
      <Link to={`/platform/studios/${refund.studioId}`} className="font-medium text-link hover:underline">
        {refund.studioName}
      </Link>
      <span className="tabular-nums font-medium">{refundAmount(refund.amount, refund.currency)}</span>
    </div>
  );
}

function PaidRefundRow({ refund }: { refund: SubscriptionRefundListItem }) {
  return (
    <>
      <RefundHeading refund={refund} />
      <p className="text-muted-foreground">
        Paid {refund.paidAt ? formatDay(refund.paidAt) : ""} · reference {refund.transferReference}
      </p>
    </>
  );
}

/** asOf: when the list was read (no clock read during render); "overdue" is relative to it. */
function OwedRefundRow({ refund, asOf }: { refund: SubscriptionRefundListItem; asOf: number }) {
  const [open, setOpen] = useState(false);
  const [reference, setReference] = useState("");
  const [failure, setFailure] = useState<string | null>(null);
  const [markPaid, { isLoading }] = useMarkRefundPaidMutation();
  const inputId = useId();
  const overdue = asOf > 0 && new Date(refund.dueBy).getTime() < asOf;
  const amount = refundAmount(refund.amount, refund.currency);

  async function confirm() {
    setFailure(null);
    try {
      await markPaid({ refundId: refund.id, reference: reference.trim() }).unwrap();
    } catch (err) {
      setFailure(extractErrorMessage(err, "The refund wasn't marked as paid."));
    }
  }

  return (
    <>
      <RefundHeading refund={refund} />
      <p className={overdue ? "text-destructive-text" : "text-muted-foreground"}>
        {refund.rule === "UpgradeUnusedDays" ? "Upgrade, unused days" : refund.rule === "FirstMonth" ? "First month, in full" : "Cancellation"} · Owed since {formatDay(refund.createdAt)} · {overdue ? "overdue: was due" : "due"} by {formatDay(refund.dueBy)}
      </p>
      {!open ? (
        <Button size="sm" variant="outline" className="h-7 px-2 text-xs" onClick={() => setOpen(true)}>
          Mark as paid
        </Button>
      ) : (
        <div role="group" aria-label={`Mark ${amount} to ${refund.studioName} as paid`} className="rounded-md border p-2 space-y-2">
          <p>Paid {amount} to {refund.studioName} by bank transfer?</p>
          <div className="space-y-1">
            <Label htmlFor={inputId} className="text-xs">Transfer reference</Label>
            <Input id={inputId} value={reference} maxLength={64} onChange={(e) => setReference(e.target.value)}
                   className="h-8 text-xs" aria-describedby={`${inputId}-hint`} />
            <p id={`${inputId}-hint`} className="text-[11px] text-muted-foreground">
              The reference on your bank transfer. Never an account number: TattooOS stores no bank details.
            </p>
          </div>
          {failure && <p role="alert" className="text-destructive-text">{failure}</p>}
          <div className="flex gap-2">
            <Button size="sm" className="h-7 px-2 text-xs" disabled={isLoading || reference.trim() === ""}
                    onClick={() => void confirm()}>
              Mark as paid
            </Button>
            <Button size="sm" variant="ghost" className="h-7 px-2 text-xs" disabled={isLoading}
                    onClick={() => { setOpen(false); setFailure(null); }}>
              Back
            </Button>
          </div>
          <p className="text-[11px] text-muted-foreground">
            Recorded in the <Link className="text-link underline" to={`/platform/audit-log?studioId=${refund.studioId}&action=${AUDIT_ACTIONS.refundMarkedPaid}`}>audit log</Link>.
          </p>
        </div>
      )}
    </>
  );
}
