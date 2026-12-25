import { useEffect, useRef, useState } from "react";
import { toast } from "sonner";
import { Loader2, Send } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Textarea } from "@/shared/components/ui/textarea";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { useAppSelector } from "@/app/hooks";
import {
  useGetFeedbackMessagesQuery,
  useMarkSupportRequestReadMutation,
  usePostFeedbackMessageMutation,
} from "../feedbackApi";
import {
  FEEDBACK_TYPE, supportReference, type MyFeedbackReportResponse, type FeedbackStatus,
} from "../feedback.types";
import { useSupportHub } from "../useSupportHub";
import { usePageVisible } from "@/shared/hooks/usePageVisible";
import { StoredFileLink } from "@/shared/components/StoredFileLink";
import { ImageWithFallback } from "@/shared/components/ImageWithFallback";

const STATUS_BADGE: Record<FeedbackStatus, string> = {
  Open:      "bg-blue-500/15 text-info-text",
  Reviewing: "bg-amber-500/10 text-warning-text",
  Resolved:  "bg-green-500/10 text-success-text",
  Dismissed: "bg-muted text-muted-foreground",
};

function fmt(date: string): string {
  return new Date(date).toLocaleString("en-GB", {
    day: "numeric", month: "short", hour: "2-digit", minute: "2-digit",
  });
}

interface SupportTicketThreadProps {
  report:    MyFeedbackReportResponse;
  canReply?: boolean;
  /** The person who sent it is looking at it: an answer on their screen is a read one. */
  isMine?:   boolean;
}

export function SupportTicketThread({ report, canReply = true, isMine = false }: SupportTicketThreadProps) {
  const [reply, setReply] = useState("");
  const currentUserId = useAppSelector((s) => s.auth.user?.id);
  const currentRole   = useAppSelector((s) => s.auth.role);
  const { data: messages, isLoading } = useGetFeedbackMessagesQuery(report.id);
  const [postMessage, { isLoading: isSending }] = usePostFeedbackMessageMutation();

  useSupportHub(report.id);

  // Once for each answer, and only while the tab is in front: with one in the background, the dot stays.
  const [markRead] = useMarkSupportRequestReadMutation();
  const isVisible = usePageVisible();
  const markedAnswer = useRef<string | undefined>(undefined);
  const newestAnswer = messages?.findLast((m) => m.authorUserId !== currentUserId)?.id;
  useEffect(() => {
    if (!isMine || !isVisible || !newestAnswer || markedAnswer.current === newestAnswer) return;
    markedAnswer.current = newestAnswer;
    markRead(report.id).unwrap().catch(() => { markedAnswer.current = undefined; });
  }, [isMine, isVisible, newestAnswer, markRead, report.id]);

  // Mirrors PostFeedbackMessageHandler's own reopen condition — only a studio-side reply
  // (not admin) on an already-closed ticket can change the report row.
  const mayReopen = currentRole !== "admin" && (report.status === "Resolved" || report.status === "Dismissed");

  async function handleSend() {
    const body = reply.trim();
    if (!body) return;
    try {
      await postMessage({ feedbackReportId: report.id, body, mayReopen }).unwrap();
      setReply("");
    } catch {
      toast.error("Failed to send message.");
    }
  }

  return (
    <div className="space-y-3">
      <div className="flex items-center justify-between gap-2">
        <div className="min-w-0">
          <p className="text-sm font-medium break-words">{report.title}</p>
          {report.type === FEEDBACK_TYPE.SupportRequest && (
            <p className="text-xs text-muted-foreground">{supportReference(report.id)}</p>
          )}
        </div>
        <span className={cn("text-xs px-1.5 py-0.5 rounded-full font-medium shrink-0", STATUS_BADGE[report.status])}>
          {report.status}
        </span>
      </div>

      <div className="space-y-2 max-h-64 overflow-y-auto pr-1">
        <div className="rounded-md bg-muted/50 px-3 py-2 text-sm space-y-2">
          <p className="whitespace-pre-wrap">{report.body}</p>
          {!!report.attachmentUrls?.length && (
            <div className="flex flex-wrap gap-2">
              {/* Images only: the feedback picker takes images only since VID1, so no video can be attached. */}
              {report.attachmentUrls.map((url, i) => (
                <StoredFileLink
                  key={i}
                  href={url}
                  className="block h-16 w-16 rounded-md overflow-hidden border border-border/40 bg-background shrink-0"
                >
                  <ImageWithFallback src={url} alt="Feedback attachment" className="h-full w-full object-cover" />
                </StoredFileLink>
              ))}
            </div>
          )}
        </div>

        {isLoading && (
          <div className="space-y-2">
            <Skeleton className="h-10 w-3/4" />
            <Skeleton className="h-10 w-2/3 ml-auto" />
          </div>
        )}

        {!isLoading && messages?.map((m) => (
          <div
            key={m.id}
            className={cn(
              "rounded-md px-3 py-2 text-sm max-w-[85%]",
              m.authorUserId === currentUserId
                ? "bg-primary text-primary-foreground ml-auto"
                : "bg-muted",
            )}
          >
            <p className="whitespace-pre-wrap">{m.body}</p>
            <p className={cn(
              "text-[10px] mt-1",
              m.authorUserId === currentUserId ? "text-primary-foreground/70" : "text-muted-foreground",
            )}>
              {m.authorRole} · {fmt(m.createdAt)}
            </p>
          </div>
        ))}
      </div>

      {canReply && (
        <div className="flex items-end gap-2 pt-1">
          <Textarea
            value={reply}
            onChange={(e) => setReply(e.target.value)}
            placeholder="Type a reply…"
            rows={2}
            disabled={isSending}
            className="resize-none text-sm"
          />
          <Button
            type="button"
            size="icon"
            className="h-9 w-9 shrink-0"
            disabled={isSending || !reply.trim()}
            onClick={handleSend}
            aria-label="Send reply"
          >
            {isSending ? <Loader2 className="h-4 w-4 animate-spin" /> : <Send className="h-4 w-4" />}
          </Button>
        </div>
      )}
    </div>
  );
}
