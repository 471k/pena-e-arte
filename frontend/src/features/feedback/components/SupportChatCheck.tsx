import { useState, type ReactElement } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { Button } from "@/shared/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/shared/components/ui/dialog";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Textarea } from "@/shared/components/ui/textarea";
import { cn } from "@/shared/utils/cn";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useGetSupportChatFiguresQuery, useReadSupportChatMutation } from "../feedbackApi";
import type { SupportChatFigures } from "../feedback.types";
import { fieldProps } from "../requestForm";
import { Field } from "./RequestFields";

const OUTCOME_LABEL: Record<string, string> = {
  answered:        "Answered",
  "no-answer":     "No answer",
  escalated:       "Passed to a person",
  "quota-blocked": "Limit reached",
  "fixed-reply":   "Fixed reply",
};
const schema = z.object({
  reason: z.string().trim().min(10, "Say why in at least 10 characters.").max(500, "Keep it under 500 characters."),
});
type ReasonForm = z.infer<typeof schema>;

function time(date: string): string {
  return new Date(date).toLocaleString("en-GB", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });
}

/** The chat behind a request: its figures for free, its text only for a reason that the sender's request will show the day of. */
export function SupportChatCheck({ requestId }: { requestId: string }): ReactElement {
  const { data: figures, isLoading, isError, refetch } = useGetSupportChatFiguresQuery(requestId);
  const [asksWhy, setAsksWhy] = useState<boolean>(false);
  const [read, reading] = useReadSupportChatMutation();

  return (
    <section aria-labelledby={`chat-${requestId}`} className="space-y-2 border-t pt-3">
      <h3 id={`chat-${requestId}`} className="text-xs font-medium">The chat it came from</h3>
      {isLoading && <Skeleton className="h-16 w-full" />}
      {isError && (
        <p role="alert" className="text-xs text-destructive-text">
          That didn&apos;t load. Chats are deleted after 7 days, so it may be gone.{" "}
          <button type="button" className="underline underline-offset-2" onClick={() => refetch()}>Try again</button>
        </p>
      )}
      {figures && <Figures figures={figures} />}
      {figures && !reading.data && (
        <Button size="sm" variant="outline" className="h-auto min-h-10 max-w-full whitespace-normal" onClick={() => setAsksWhy(true)}>
          Read the chat
        </Button>
      )}
      {reading.data && (
        <ol
          aria-label="The chat" tabIndex={0}
          className="max-h-80 space-y-2 overflow-y-auto rounded-md pr-1 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
        >
          {reading.data.lines.map((line, i) => (
            <li key={i} className={cn("max-w-[85%] rounded-md px-3 py-2 text-sm", line.fromPerson ? "ml-auto border bg-background" : "bg-muted")}>
              <p className="text-[10px] text-muted-foreground">{line.fromPerson ? "They wrote" : "The assistant"} · {time(line.at)}</p>
              <p className="whitespace-pre-wrap break-words">{line.text}</p>
              {line.hasPicture && <p className="text-xs text-muted-foreground">With a picture. It isn&apos;t shown here.</p>}
            </li>
          ))}
        </ol>
      )}
      <ReasonDialog
        open={asksWhy} onOpenChange={setAsksWhy}
        onRead={async (reason) => { await read({ id: requestId, reason }).unwrap(); setAsksWhy(false); }}
      />
    </section>
  );
}

function Figures({ figures }: { figures: SupportChatFigures }): ReactElement {
  return (
    <>
      {/* Focusable, so the keyboard can scroll it (axe: scrollable-region-focusable). */}
      <div
        role="region" aria-label="The chat in figures" tabIndex={0}
        className="overflow-x-auto rounded-md border bg-background focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
      >
        <table className="w-full text-xs">
          <thead>
            <tr className="border-b bg-muted/40 text-left text-muted-foreground">
              {["When", "What came of it", "Articles", "Tokens in / out", "Time", "Thumb"].map((head) => (
                <th key={head} scope="col" className="whitespace-nowrap px-2 py-1.5 font-medium">{head}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {figures.answers.map((answer, i) => (
              <tr key={i} className="border-b last:border-b-0 align-top">
                <td className="whitespace-nowrap px-2 py-1.5">{time(answer.askedAt)}</td>
                <td className="whitespace-nowrap px-2 py-1.5">{OUTCOME_LABEL[answer.outcome] ?? answer.outcome}</td>
                <td className="px-2 py-1.5">{answer.articles.join(", ") || "None"}</td>
                <td className="whitespace-nowrap px-2 py-1.5 tabular-nums">{answer.inputTokens} / {answer.outputTokens}</td>
                <td className="whitespace-nowrap px-2 py-1.5 tabular-nums">{(answer.latencyMs / 1000).toFixed(1)} s</td>
                <td className="px-2 py-1.5">{answer.helpful === null ? "None" : answer.helpful ? "Up" : "Down"}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <p className="text-xs text-muted-foreground">Figures only, no text. The chat is deleted on {time(figures.deletedAt)}.</p>
    </>
  );
}

function ReasonDialog({ open, onOpenChange, onRead }: {
  open: boolean; onOpenChange: (open: boolean) => void; onRead: (reason: string) => Promise<void>;
}): ReactElement {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle>Read this chat?</DialogTitle>
          <DialogDescription>
            It&apos;s private. Your reason and the time are kept, and whoever sent the request sees the day you read it. If it went to their
            studio, the owner sees the day too.
          </DialogDescription>
        </DialogHeader>
        <ReasonFields onCancel={() => onOpenChange(false)} onRead={onRead} />
      </DialogContent>
    </Dialog>
  );
}

function ReasonFields({ onCancel, onRead }: { onCancel: () => void; onRead: (reason: string) => Promise<void> }): ReactElement {
  const { register, handleSubmit, setError, formState: { errors, isSubmitting } } = useForm<ReasonForm>({
    resolver: zodResolver(schema), defaultValues: { reason: "" },
  });

  async function onSubmit({ reason }: ReasonForm): Promise<void> {
    try {
      await onRead(reason);
    } catch (error) {
      setError("root", { message: extractErrorMessage(error, "That didn't go through. The chat may be gone by now.") });
    }
  }

  return (
    <form noValidate className="space-y-4" onSubmit={handleSubmit(onSubmit)}>
      <Field id="chat-reason" label="Why do you need to read it?" error={errors.reason?.message}>
        <Textarea rows={3} disabled={isSubmitting} {...register("reason")} {...fieldProps("chat-reason", errors.reason?.message)} />
      </Field>
      {errors.root && <p role="alert" className="text-sm text-destructive-text">{errors.root.message}</p>}
      <div className="flex justify-end gap-2">
        <Button type="button" variant="outline" className="min-h-10" onClick={onCancel}>Cancel</Button>
        <Button type="submit" className="min-h-10" disabled={isSubmitting}>Read the chat</Button>
      </div>
    </form>
  );
}
