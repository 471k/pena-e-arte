import { useState } from "react";
import { ChevronDown, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { SupportRequestForm } from "@/features/feedback/components/SupportRequestForm";
import { SupportTicketThread } from "@/features/feedback/components/SupportTicketThread";
import { useGetMyFeedbackReportsQuery } from "@/features/feedback/feedbackApi";
import { supportReference, type MyFeedbackReportResponse } from "@/features/feedback/feedback.types";
import { cn } from "@/shared/utils/cn";

const OPEN_STATUSES = new Set(["Open", "Reviewing"]);

export function ContactSupportPanel() {
  const { data: reports, isLoading, isError, refetch } = useGetMyFeedbackReportsQuery({ type: "SupportRequest" });
  const openTicket = reports?.find((r) => OPEN_STATUSES.has(r.status));

  if (isLoading) {
    return (
      <div className="flex items-center justify-center py-12 text-muted-foreground">
        <Loader2 className="h-5 w-5 animate-spin" />
      </div>
    );
  }

  // Don't fall through to the submission form on a failed lookup — the user may already
  // have an open ticket and submitting again would create a duplicate.
  if (isError) {
    return (
      <div className="flex flex-col items-center justify-center gap-3 py-12 text-center">
        <p className="text-sm text-destructive-text">Failed to check for an existing support ticket.</p>
        <Button size="sm" variant="outline" onClick={() => refetch()}>Retry</Button>
      </div>
    );
  }

  if (openTicket) {
    return <SupportTicketThread report={openTicket} />;
  }

  return (
    <div className="space-y-6">
      <SupportRequestForm />
      {!!reports?.length && <EarlierRequests reports={reports} />}
    </div>
  );
}

/** Closed requests, newest first. The email about a reply can arrive after the request was closed, so its answer must
 *  stay readable; writing in one opens it again. */
function EarlierRequests({ reports }: { reports: MyFeedbackReportResponse[] }) {
  const [shownId, setShownId] = useState<string | null>(null);

  return (
    <section aria-labelledby="earlier-requests" className="space-y-2 border-t pt-4">
      <h3 id="earlier-requests" className="text-sm font-medium">Your earlier requests</h3>
      {reports.map((report) => {
        const shown = report.id === shownId;
        return (
          <div key={report.id} className="rounded-md border">
            <button
              type="button"
              aria-expanded={shown}
              onClick={() => setShownId(shown ? null : report.id)}
              className="flex min-h-10 w-full items-center justify-between gap-2 rounded-md px-3 py-2 text-left text-sm hover:bg-muted transition-colors"
            >
              <span className="min-w-0 break-words">
                {report.title} <span className="text-xs text-muted-foreground">{supportReference(report.id)}</span>
              </span>
              <ChevronDown
                className={cn("h-4 w-4 shrink-0 text-muted-foreground transition-transform", shown && "rotate-180")}
                aria-hidden="true"
              />
            </button>
            {shown && (
              <div className="border-t px-3 py-3">
                <SupportTicketThread report={report} />
              </div>
            )}
          </div>
        );
      })}
    </section>
  );
}
