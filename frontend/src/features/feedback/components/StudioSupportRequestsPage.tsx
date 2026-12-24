import { useState, type ReactElement } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { ChevronDown, LifeBuoy, Loader2 } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { cn } from "@/shared/utils/cn";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetStudioSupportRequestsQuery, useUpdateStudioSupportRequestStatusMutation } from "../feedbackApi";
import { FEEDBACK_STATUS, supportReference, type StudioSupportRequest } from "../feedback.types";
import { CATEGORY_LABEL, STATUS_BADGE, formatDay } from "../requestLabels";
import { FilterDate, FilterSelect } from "./FilterField";
import { SupportTicketThread } from "./SupportTicketThread";

const PAGE_SIZE = 20;
const FILTERS = ["status", "from", "to"] as const;
const STATUSES: [string, string][] = [["", "All"], ...[FEEDBACK_STATUS.Open, FEEDBACK_STATUS.Reviewing, FEEDBACK_STATUS.Resolved].map((s): [string, string] => [s, s])];
/** The owner's two. Opening a closed one again is the sender's, by writing in it. */
const STATUS_BUTTONS = [FEEDBACK_STATUS.Reviewing, FEEDBACK_STATUS.Resolved] as const;

/** Support requests clients and artists sent to the owner's studio (SUPPORT-ASSISTANT 17.2). */
export function StudioSupportRequestsPage(): ReactElement {
  useDocumentMeta({ title: "Support requests — TattooOS", canonical: "/support-requests" });
  // What people write to a studio stays there: a TattooOS admin looking at the studio doesn't get this page.
  const isAdminLooking = useAppSelector((s) => !!s.auth.impersonation);

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <LifeBuoy className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight">Support requests</h1>
      </header>
      <main className="max-w-3xl mx-auto px-4 py-4 space-y-4">
        {isAdminLooking
          ? <StatusMessage kind="info">You can&apos;t see a studio&apos;s support requests while you&apos;re viewing it.</StatusMessage>
          : <Requests />}
      </main>
    </div>
  );
}

function Requests(): ReactElement {
  const [params, setParams] = useSearchParams();
  const filter = (key: (typeof FILTERS)[number]): string => params.get(key) ?? "";
  const page: number = Math.max(1, Number.parseInt(params.get("page") ?? "1", 10) || 1);
  const anyFilter: boolean = FILTERS.some((key) => params.has(key));
  const { data, isLoading, isFetching, isError, refetch } = useGetStudioSupportRequestsQuery({
    status: filter("status") || undefined, from: filter("from") || undefined, to: filter("to") || undefined, page, pageSize: PAGE_SIZE,
  });
  const pageCount: number = data ? Math.max(1, Math.ceil(data.totalCount / PAGE_SIZE)) : 1;

  function setFilter(key: (typeof FILTERS)[number], value: string): void {
    setParams((before) => {
      const next = new URLSearchParams(before);
      if (value) next.set(key, value); else next.delete(key);
      next.delete("page");
      return next;
    }, { replace: true });
  }

  function setPage(next: number): void {
    setParams((before) => {
      const after = new URLSearchParams(before);
      after.set("page", String(next));
      return after;
    });
  }

  return (
    <>
      <p className="text-sm text-muted-foreground">
        Your clients and artists sent these to your studio. You&apos;re the only one who reads them here, and your answer reaches them in the
        app and by email.
      </p>

      <div className="grid grid-cols-[repeat(auto-fit,minmax(min(9rem,100%),1fr))] gap-3">
        <FilterSelect id="requests-status" label="Status" value={filter("status")} onChange={(v) => setFilter("status", v)} options={STATUSES} />
        <FilterDate id="requests-from" label="From" value={filter("from")} onChange={(v) => setFilter("from", v)} />
        <FilterDate id="requests-to" label="To" value={filter("to")} onChange={(v) => setFilter("to", v)} />
        <Button
          type="button" variant="outline" className="h-10 self-end" disabled={!anyFilter}
          onClick={() => setParams(new URLSearchParams(), { replace: true })}
        >
          Clear filters
        </Button>
      </div>

      {isLoading && <div className="space-y-3">{[1, 2, 3].map((i) => <Skeleton key={i} className="h-20 w-full" />)}</div>}

      {isError && (
        <div className="flex flex-col items-center gap-3 py-16">
          <p role="alert" className="text-sm text-destructive-text">That didn&apos;t load.</p>
          <Button size="sm" variant="outline" className="min-h-10" onClick={() => refetch()}>Try again</Button>
        </div>
      )}

      {!isLoading && !isError && data?.items.length === 0 && (
        <div className="flex flex-col items-center gap-3 py-16 text-center">
          <LifeBuoy className="h-10 w-10 text-muted-foreground/30" aria-hidden="true" />
          <p className="text-sm text-muted-foreground">
            {anyFilter ? "Nothing matches these filters." : "No requests yet. When someone writes to your studio from Help, it shows up here."}
          </p>
        </div>
      )}

      {!isError && data?.items.map((request) => <RequestCard key={request.id} request={request} />)}

      {!isError && data && data.totalCount > PAGE_SIZE && (
        <nav aria-label="Support request pages" className="flex flex-wrap items-center justify-between gap-2 text-sm">
          <Button type="button" variant="outline" size="sm" className="min-h-10" disabled={page <= 1 || isFetching} onClick={() => setPage(page - 1)}>
            Newer
          </Button>
          <span aria-live="polite">Page {page} of {pageCount}</span>
          <Button type="button" variant="outline" size="sm" className="min-h-10" disabled={page >= pageCount || isFetching} onClick={() => setPage(page + 1)}>
            Older
          </Button>
        </nav>
      )}
    </>
  );
}

function RequestCard({ request }: { request: StudioSupportRequest }): ReactElement {
  const [expanded, setExpanded] = useState<boolean>(false);
  const [updateStatus, { isLoading, originalArgs }] = useUpdateStudioSupportRequestStatusMutation();
  const sender: string = request.submitterName ?? "Someone who is no longer in your studio";

  async function handleStatus(status: (typeof STATUS_BUTTONS)[number]): Promise<void> {
    try {
      await updateStatus({ id: request.id, status }).unwrap();
      toast.success(`Marked as ${status.toLowerCase()}.`);
    } catch (error) {
      toast.error(extractErrorMessage(error, "That didn't go through. Try again."));
    }
  }

  return (
    <Card>
      <CardContent className="p-0">
        <button
          type="button" aria-expanded={expanded} onClick={() => setExpanded((e) => !e)}
          className="flex w-full items-start gap-2 rounded-md p-4 text-left hover:bg-muted/50 transition-colors"
        >
          <span className="min-w-0 flex-1 space-y-1">
            <span className="flex flex-wrap items-center gap-2">
              <span className={cn("shrink-0 rounded-full px-1.5 py-0.5 text-xs font-medium", STATUS_BADGE[request.status])}>{request.status}</span>
              <span className="min-w-0 break-words text-sm font-medium">{request.title}</span>
            </span>
            <span className="block text-xs text-muted-foreground">
              {sender} ({request.submitterRole}) · {CATEGORY_LABEL[request.category]} · {formatDay(request.createdAt)} · {supportReference(request.id)}
            </span>
          </span>
          <ChevronDown className={cn("mt-0.5 h-4 w-4 shrink-0 text-muted-foreground transition-transform", expanded && "rotate-180")} aria-hidden="true" />
        </button>

        {expanded && (
          <div className="space-y-3 border-t p-4">
            {request.clientId !== null && (
              <Link to={`/clients/${request.clientId}`} className="text-sm underline underline-offset-2">Open {sender}&apos;s profile</Link>
            )}
            <SupportTicketThread report={request} />
            <div className="flex flex-wrap gap-2">
              {STATUS_BUTTONS.map((status) => (
                <Button
                  key={status} size="sm" variant={request.status === status ? "default" : "outline"} className="min-h-10"
                  aria-pressed={request.status === status} disabled={isLoading || request.status === status} onClick={() => handleStatus(status)}
                >
                  {isLoading && originalArgs?.status === status && <Loader2 className="mr-1.5 h-4 w-4 animate-spin" aria-hidden="true" />}
                  {status}
                </Button>
              ))}
            </div>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
