import { useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { FileText } from "lucide-react";
import { toast } from "sonner";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import {
  useEditFiscalInvoiceMutation,
  useGetInvoicesToIssueQuery,
  useRecordFiscalInvoiceMutation,
  useSetFiscalInvoiceNeededMutation,
} from "@/features/platform/platformApi";
import type { InvoiceItemStatus, InvoiceToIssue } from "@/features/platform/platform.types";
import {
  INVOICES_EMPTY, NIVF_MESSAGE, STATUS_FILTERS, amountLines, buyerIdText, formatTiraneDay, formatTiraneTime,
  isMonth, isNivf, isStatusFilter, itemLine, kindLabel, selfCareText, statusLabel, timingLine, tiraneToday,
} from "@/features/platform/invoicesToIssue";

const STATUS_STYLES: Record<InvoiceItemStatus, string> = {
  Overdue:   "bg-destructive/10 text-destructive-text",
  Due:       "bg-warning/15 text-warning-text",
  Issued:    "bg-success/15 text-success-text",
  NotNeeded: "bg-muted text-muted-foreground",
};

type Editing = { sourceId: string; mode: "nivf" | "notNeeded" } | null;

function NivfForm({ row, onDone }: { row: InvoiceToIssue; onDone: () => void }) {
  const editing = row.status === "Issued";
  const [nivf, setNivf] = useState(row.nivf ?? "");
  const [issuedOn, setIssuedOn] = useState(row.issuedOn ?? tiraneToday());
  const [tried, setTried] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [record, { isLoading: recording }] = useRecordFiscalInvoiceMutation();
  const [edit, { isLoading: editingNow }] = useEditFiscalInvoiceMutation();
  const busy = recording || editingNow;
  const nivfInvalid = !isNivf(nivf);
  const id = `nivf-${row.sourceId}`;

  async function save() {
    setTried(true);
    setError(null);
    if (nivfInvalid || !issuedOn) return;
    const args = { kind: row.kind, sourceId: row.sourceId, nivf: nivf.trim(), issuedOn };
    try {
      await (editing ? edit(args) : record(args)).unwrap();
      toast.success(editing ? "NIVF updated." : "NIVF recorded: the invoice is issued.");
      onDone();
    } catch (err) {
      setError(extractErrorMessage(err, "The NIVF couldn't be saved. Try again."));
    }
  }

  return (
    <div className="flex flex-wrap items-end gap-2 rounded-md border border-input p-2" data-testid="nivf-form">
      <div className="space-y-1">
        <Label htmlFor={id} className="text-xs">NIVF</Label>
        <Input id={id} value={nivf} onChange={(e) => setNivf(e.target.value)} className="h-8 w-80 font-mono text-xs"
          aria-invalid={tried && nivfInvalid} aria-describedby={tried && nivfInvalid ? `${id}-error` : undefined}
          autoComplete="off" disabled={busy} />
        {tried && nivfInvalid && <p id={`${id}-error`} className="text-xs text-destructive-text">{NIVF_MESSAGE}</p>}
      </div>
      <div className="space-y-1">
        <Label htmlFor={`${id}-date`} className="text-xs">Issue date</Label>
        <Input id={`${id}-date`} type="date" value={issuedOn} max={tiraneToday()} onChange={(e) => setIssuedOn(e.target.value)}
          className="h-8 w-40 text-xs" disabled={busy} />
      </div>
      <Button type="button" size="sm" className="h-8 text-xs" onClick={() => void save()} disabled={busy}>
        {editing ? "Save NIVF" : "Record NIVF"}
      </Button>
      <Button type="button" size="sm" variant="ghost" className="h-8 text-xs" onClick={onDone} disabled={busy}>Cancel</Button>
      {error && <p role="alert" className="basis-full text-xs text-destructive-text">{error}</p>}
    </div>
  );
}

function NotNeededForm({ row, onDone }: { row: InvoiceToIssue; onDone: () => void }) {
  const [reason, setReason] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [setNeeded, { isLoading }] = useSetFiscalInvoiceNeededMutation();
  const id = `reason-${row.sourceId}`;

  async function confirm() {
    setError(null);
    try {
      await setNeeded({ kind: row.kind, sourceId: row.sourceId, needed: false, reason: reason.trim() || undefined }).unwrap();
      toast.success("Marked as not needing an invoice.");
      onDone();
    } catch (err) {
      setError(extractErrorMessage(err, "That couldn't be saved. Try again."));
    }
  }

  return (
    <div className="flex flex-wrap items-end gap-2 rounded-md border border-input p-2">
      <div className="space-y-1">
        <Label htmlFor={id} className="text-xs">Why no invoice is needed (optional)</Label>
        <Input id={id} value={reason} maxLength={200} onChange={(e) => setReason(e.target.value)} className="h-8 w-80 text-xs"
          disabled={isLoading} />
      </div>
      <Button type="button" size="sm" variant="outline" className="h-8 text-xs" onClick={() => void confirm()} disabled={isLoading}>
        Mark not needed
      </Button>
      <Button type="button" size="sm" variant="ghost" className="h-8 text-xs" onClick={onDone} disabled={isLoading}>Cancel</Button>
      {error && <p role="alert" className="basis-full text-xs text-destructive-text">{error}</p>}
    </div>
  );
}

function RowActions({ row, onEdit }: { row: InvoiceToIssue; onEdit: (mode: "nivf" | "notNeeded") => void }) {
  const [setNeeded, { isLoading }] = useSetFiscalInvoiceNeededMutation();
  const open = row.status === "Due" || row.status === "Overdue";

  async function copy() {
    try {
      await navigator.clipboard.writeText(selfCareText(row));
      toast.success("Copied for SelfCare.");
    } catch {
      toast.error("Couldn't copy: your browser blocked the clipboard.");
    }
  }

  async function needed() {
    try {
      await setNeeded({ kind: row.kind, sourceId: row.sourceId, needed: true }).unwrap();
      toast.success("This item needs an invoice again.");
    } catch (err) {
      toast.error(extractErrorMessage(err, "That couldn't be saved. Try again."));
    }
  }

  return (
    <div className="flex flex-col items-start gap-1">
      <Button type="button" size="sm" variant="outline" className="h-7 text-xs" onClick={() => void copy()}>
        Copy for SelfCare
      </Button>
      {open && (
        <>
          <Button type="button" size="sm" className="h-7 text-xs" onClick={() => onEdit("nivf")}>Record NIVF</Button>
          <Button type="button" size="sm" variant="ghost" className="h-7 text-xs" onClick={() => onEdit("notNeeded")}>Not needed</Button>
        </>
      )}
      {row.status === "Issued" && (
        <Button type="button" size="sm" variant="ghost" className="h-7 text-xs" onClick={() => onEdit("nivf")}>Edit NIVF</Button>
      )}
      {row.status === "NotNeeded" && (
        <Button type="button" size="sm" variant="ghost" className="h-7 text-xs" onClick={() => void needed()} disabled={isLoading}>
          Needs an invoice
        </Button>
      )}
    </div>
  );
}

function InvoiceRow({ row, editing, setEditing }: { row: InvoiceToIssue; editing: Editing; setEditing: (e: Editing) => void }) {
  const { lek, euro } = amountLines(row);
  const mine = editing?.sourceId === row.sourceId ? editing : null;
  const timing = timingLine(row);
  const open = row.status === "Due" || row.status === "Overdue";

  return (
    <>
      <tr className="border-b align-top" data-testid={`invoice-row-${row.sourceId}`}>
        <td className="px-3 py-2 whitespace-nowrap">
          {formatTiraneTime(row.receivedAt)}
          <span className="block text-[11px] text-muted-foreground">Due by {formatTiraneTime(row.dueBy)}</span>
        </td>
        <td className="px-3 py-2">
          <Link to={`/platform/studios/${row.studioId}`} className="font-medium underline-offset-4 hover:underline">
            {row.studioName || row.studioId.slice(0, 8)}
          </Link>
          {row.isTestStudio && (
            <span className="ml-1 rounded-full bg-muted px-1.5 py-0.5 text-[10px] text-muted-foreground">Test studio</span>
          )}
          {row.buyer.isComplete || row.buyer.fromIssuedRecord ? (
            <span className="block text-[11px]">
              {row.buyer.name}
              <span className="block text-muted-foreground">{buyerIdText(row)}</span>
              <span className="block text-muted-foreground">{row.buyer.address}</span>
            </span>
          ) : (
            <span className="block text-[11px] text-warning-text">
              No business details yet: ask the owner to add them on Billing before you issue the invoice.
            </span>
          )}
        </td>
        <td className="px-3 py-2">
          <span className="font-medium">{kindLabel(row)}</span>
          <span className="block text-[11px] text-muted-foreground">{itemLine(row)}</span>
          {timing && (
            <span className={`block text-[11px] ${row.paymentMethod === "Cash" && open ? "font-medium text-warning-text" : "text-muted-foreground"}`}>
              {timing}
            </span>
          )}
        </td>
        <td className="px-3 py-2 whitespace-nowrap">
          {lek}
          {euro && <span className="block text-[11px] text-muted-foreground">{euro}</span>}
        </td>
        <td className="px-3 py-2">
          <span className={`rounded-full px-2 py-0.5 text-[11px] font-medium ${STATUS_STYLES[row.status]}`}>{statusLabel(row.status)}</span>
          {row.nivf && <span className="block break-all font-mono text-[10px] text-muted-foreground">NIVF {row.nivf}</span>}
          {row.issuedOn && <span className="block text-[11px] text-muted-foreground">Issued {formatTiraneDay(row.issuedOn)}</span>}
          {row.notNeededReason && <span className="block text-[11px] text-muted-foreground">{row.notNeededReason}</span>}
        </td>
        <td className="px-3 py-2">
          <RowActions row={row} onEdit={(mode) => setEditing({ sourceId: row.sourceId, mode })} />
        </td>
      </tr>
      {mine && (
        <tr className="border-b">
          <td colSpan={6} className="px-3 py-2">
            {mine.mode === "nivf"
              ? <NivfForm row={row} onDone={() => setEditing(null)} />
              : <NotNeededForm row={row} onDone={() => setEditing(null)} />}
          </td>
        </tr>
      )}
    </>
  );
}

/** RUN17 (D3-D6): the platform admin's list of fiscal invoices to issue by hand on SelfCare. */
export function InvoicesToIssuePage() {
  useDocumentMeta({ title: "Invoices to issue — Platform Admin", canonical: "/platform/invoices" });

  // The filters live in the URL, like the other admin lists: a reload or a shared link keeps them.
  const [params, setParams] = useSearchParams();
  const rawStatus = params.get("status");
  const status = rawStatus === "all" ? undefined : isStatusFilter(rawStatus) ? rawStatus : "Open";
  const rawMonth = params.get("month");
  const month = isMonth(rawMonth) ? rawMonth : undefined;
  const [editing, setEditing] = useState<Editing>(null);

  function setParam(key: "status" | "month", value: string) {
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      if (value) next.set(key, value); else next.delete(key);
      return next;
    }, { replace: true });
  }

  const { data, isLoading, isError, refetch } = useGetInvoicesToIssueQuery({
    ...(status ? { status } : {}),
    ...(month ? { month } : {}),
  });
  const toIssue = data ? data.counts.due + data.counts.overdue : 0;

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <FileText className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight text-base">Invoices to issue</h1>
        {data && toIssue > 0 && (
          <span className="ml-1 text-xs px-1.5 py-0.5 rounded-full bg-muted text-muted-foreground font-medium"
            aria-label={`${toIssue} to issue`}>
            {toIssue}
          </span>
        )}
      </header>

      <main className="max-w-6xl mx-auto px-4 py-4 space-y-4">
        <p className="text-xs text-muted-foreground">
          Every card payment, paid refund and paid cash activation needs a fiscal invoice. Issue it on SelfCare within 72
          hours of the payment (a refund gets a corrective invoice), then record its NIVF here. Times are Tirana's. Euro
          amounts are invoiced in lek at the Bank of Albania rate of the payment's day.
        </p>

        <div className="grid grid-cols-2 page-md:grid-cols-3 gap-3">
          <div className="space-y-1">
            <Label htmlFor="filter-invoice-status" className="text-xs">Status</Label>
            <select id="filter-invoice-status" value={rawStatus === "all" ? "all" : status}
              onChange={(e) => setParam("status", e.target.value === "Open" ? "" : e.target.value)}
              className="h-8 w-full rounded-md border border-input bg-background px-2 text-xs">
              {STATUS_FILTERS.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
              <option value="all">All</option>
            </select>
          </div>
          <div className="space-y-1">
            <Label htmlFor="filter-invoice-month" className="text-xs">Month received</Label>
            <Input id="filter-invoice-month" type="month" value={month ?? ""} onChange={(e) => setParam("month", e.target.value)}
              className="h-8 text-xs" />
          </div>
        </div>

        {isLoading && (
          <div className="space-y-2">
            {[1, 2, 3].map((i) => <Skeleton key={i} className="h-10 w-full" />)}
          </div>
        )}

        {isError && (
          <p className="text-center text-sm text-destructive-text py-16" role="alert">
            Failed to load the invoices to issue.{" "}
            <button type="button" className="underline" onClick={() => void refetch()}>Try again</button>
          </p>
        )}

        {!isLoading && !isError && data && (data.items.length === 0 ? (
          <p className="text-center text-xs text-muted-foreground py-12">{INVOICES_EMPTY}</p>
        ) : (
          <div className="relative overflow-x-auto rounded-md border">
            <table className="w-full text-xs">
              <thead>
                <tr className="border-b bg-muted/40 text-left text-muted-foreground">
                  <th className="px-3 py-2 font-medium">Received (Tirana)</th>
                  <th className="px-3 py-2 font-medium">Studio and buyer</th>
                  <th className="px-3 py-2 font-medium">Item</th>
                  <th className="px-3 py-2 font-medium">Amount</th>
                  <th className="px-3 py-2 font-medium">Status</th>
                  <th className="px-3 py-2 font-medium"><span className="sr-only">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                {data.items.map((row) => <InvoiceRow key={row.sourceId} row={row} editing={editing} setEditing={setEditing} />)}
              </tbody>
            </table>
          </div>
        ))}
      </main>
    </div>
  );
}
