import { useState, type ReactElement } from "react";
import { ChevronDown, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { SupportRequestForm } from "@/features/feedback/components/SupportRequestForm";
import { SupportTicketThread } from "@/features/feedback/components/SupportTicketThread";
import { useGetMyFeedbackReportsQuery } from "@/features/feedback/feedbackApi";
import { supportReference, type MyFeedbackReportResponse, type SupportRequestSent } from "@/features/feedback/feedback.types";
import type { RequestDraft } from "@/features/support/requestDraft";
import { cn } from "@/shared/utils/cn";

const isOpen = ({ status }: MyFeedbackReportResponse): boolean => status === "Open" || status === "Reviewing";
/** The one to show first: with an answer they haven't read, or else one that isn't done. */
const firstToShow = (reports: MyFeedbackReportResponse[]): string | null => (reports.find((r) => r.hasNewAnswer) ?? reports.find(isOpen))?.id ?? null;

interface ContactSupportPanelProps {
  draft?: RequestDraft;
  /** Straight to the form, also for someone who has a request already. */
  startsWriting?: boolean;
  /** Pictures are switched on. */
  takesPictures?: boolean;
}

/** The person's support requests: the one that matters now is open, the others are a list, and a new one can always be written. */
export function ContactSupportPanel({ draft, startsWriting = false, takesPictures = false }: ContactSupportPanelProps): ReactElement {
  const { data: reports, isLoading, isError, refetch } = useGetMyFeedbackReportsQuery({ type: "SupportRequest" });
  const [isWriting, setIsWriting] = useState<boolean>(startsWriting);
  const [sent, setSent] = useState<SupportRequestSent | null>(null);
  // Chosen once: reading an answer in a closed request changes the list, and must not take the answer off the screen.
  const [currentId, setCurrentId] = useState<string | null | undefined>(undefined);
  if (reports && currentId === undefined) setCurrentId(firstToShow(reports));

  if (isLoading) {
    return (
      <div className="flex items-center justify-center py-12 text-muted-foreground">
        <Loader2 className="h-5 w-5 animate-spin" />
      </div>
    );
  }

  // Don't fall through to the submission form on a failed lookup — the user may already
  // have an open ticket and submitting again would create a duplicate.
  if (isError || !reports) {
    return (
      <div className="flex flex-col items-center justify-center gap-3 py-12 text-center">
        <p className="text-sm text-destructive-text">Failed to check for an existing support ticket.</p>
        <Button size="sm" variant="outline" onClick={() => refetch()}>Retry</Button>
      </div>
    );
  }

  const current: MyFeedbackReportResponse | undefined = reports.find((r) => r.id === currentId);
  const showsForm: boolean = isWriting || (!current && !sent);
  // Whoever has a request already and asks for another one starts with an empty text, not with what they sent.
  const isFirst: boolean = !sent && (startsWriting || reports.length === 0);
  const formDraft: RequestDraft | undefined = draft && (isFirst ? draft : { ...draft, text: "", pictures: [] });
  const others: MyFeedbackReportResponse[] = reports.filter((r) => showsForm || r !== current);

  return (
    <div className="space-y-6">
      {sent && !isWriting && (
        <StatusMessage kind="success">
          Sent. {sent.routedTo === "StudioOwner" ? "Your studio's owner" : "The TattooOS team"} reads it and answers here and by email. Your
          number is <strong>{sent.reference}</strong>.
        </StatusMessage>
      )}
      {showsForm ? (
        <SupportRequestForm draft={formDraft} takesPictures={takesPictures} onSent={(answer) => { setSent(answer); setCurrentId(answer.id); setIsWriting(false); }} />
      ) : (
        <>
          {current && <SupportTicketThread key={current.id} report={current} isMine />}
          <Button type="button" variant="outline" size="sm" className="min-h-10" onClick={() => setIsWriting(true)}>Write a new request</Button>
        </>
      )}
      {others.length > 0 && <RequestList title={others.some(isOpen) ? "Your other requests" : "Your earlier requests"} reports={others} />}
    </div>
  );
}

/** Newest first. The email about a reply can arrive after the request was closed, so its answer must stay readable;
 *  writing in a closed one opens it again. */
function RequestList({ title, reports }: { title: string; reports: MyFeedbackReportResponse[] }): ReactElement {
  const [shownId, setShownId] = useState<string | null>(null);

  return (
    <section aria-labelledby="other-requests" className="space-y-2 border-t pt-4">
      <h3 id="other-requests" className="text-sm font-medium">{title}</h3>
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
                {report.hasNewAnswer && <span className="ml-1 text-xs font-medium text-info-text">New answer</span>}
              </span>
              <ChevronDown
                className={cn("h-4 w-4 shrink-0 text-muted-foreground transition-transform", shown && "rotate-180")}
                aria-hidden="true"
              />
            </button>
            {shown && (
              <div className="border-t px-3 py-3">
                <SupportTicketThread report={report} isMine />
              </div>
            )}
          </div>
        );
      })}
    </section>
  );
}
