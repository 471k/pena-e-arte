import { useEffect, useRef, useState, type RefObject } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { Loader2, MessageSquareText, Pencil, Plus, RotateCw, Trash2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogTrigger } from "@/shared/components/ui/dialog";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Textarea } from "@/shared/components/ui/textarea";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useCoarsePointer } from "@/shared/hooks/useCoarsePointer";
import { useResultCountAnnouncement } from "@/shared/hooks/useResultCountAnnouncement";
import { apiErrorBody } from "@/shared/utils/apiError";
import { fold } from "@/shared/utils/textMatch";
import {
  useCreateSavedReplyMutation, useDeleteSavedReplyMutation, useGetSavedRepliesQuery, useUpdateSavedReplyMutation,
} from "../messagingApi";
import { MAX_MESSAGE_LENGTH, MAX_REPLY_TITLE_LENGTH, MAX_SAVED_REPLIES } from "../messageLimits";
import type { SavedReply } from "../messaging.types";

const schema = z.object({
  title: z.string().trim().min(1, "Give the reply a title.").max(MAX_REPLY_TITLE_LENGTH, `The title can have at most ${MAX_REPLY_TITLE_LENGTH} characters.`),
  body:  z.string().trim().min(1, "Write the reply's text.").max(MAX_MESSAGE_LENGTH, "The text can have at most 2,000 characters."),
});
type FormValues = z.infer<typeof schema>;

/** One dialog, one thing in it at a time: a dialog on top of a dialog would take the focus and the page from the first. */
type View = { is: "list" } | { is: "form"; reply?: SavedReply; body?: string } | { is: "delete"; reply: SavedReply };

const TITLES: Record<View["is"], (view: View) => string> = {
  list:   () => "Saved replies",
  form:   (view) => (view.is === "form" && view.reply ? "Edit reply" : "New reply"),
  delete: () => "Delete this reply?",
};

interface SavedRepliesProps {
  /** The message box: it takes the keyboard after a reply was put in it. */
  boxRef: RefObject<HTMLTextAreaElement | null>;
  /** What is in the box now, for "Save as reply". */
  draft: string;
  /** Puts the text in the box where the cursor is. False when the message would become too long. */
  onInsert: (text: string) => boolean;
}

export function SavedReplies({ boxRef, draft, onInsert }: SavedRepliesProps) {
  const touch = useCoarsePointer();
  const [open, setOpen] = useState(false);
  const [view, setView] = useState<View>({ is: "list" });
  const titleRef = useRef<HTMLHeadingElement>(null);
  const inserted = useRef(false);

  /** The button that was pressed goes with the view it was in; the dialog's title keeps the keyboard's place. */
  function showList() {
    setView({ is: "list" });
    titleRef.current?.focus();
  }

  return (
    <Dialog
      open={open}
      onOpenChange={(next) => {
        if (next) { setView({ is: "list" }); inserted.current = false; }
        setOpen(next);
      }}
    >
      <DialogTrigger asChild>
        <Button type="button" variant="ghost" size="sm" className="-ml-2 gap-1.5 px-2 text-xs text-muted-foreground pointer-coarse:h-11">
          <MessageSquareText aria-hidden="true" className="h-3.5 w-3.5" />
          Saved replies
        </Button>
      </DialogTrigger>
      <DialogContent
        aria-describedby={undefined}
        className="max-h-dvh overflow-y-auto"
        // On a touch screen the cursor in the search field would raise the keyboard over the list.
        onOpenAutoFocus={(e) => {
          if (!touch) return;
          e.preventDefault();
          titleRef.current?.focus();
        }}
        onCloseAutoFocus={(e) => {
          if (!inserted.current) return;
          e.preventDefault();
          boxRef.current?.focus();
        }}
      >
        <DialogHeader>
          <DialogTitle ref={titleRef} tabIndex={-1} className="focus:outline-hidden">{TITLES[view.is](view)}</DialogTitle>
        </DialogHeader>
        {view.is === "list" && (
          <ReplyList
            draft={draft}
            onShow={setView}
            onChoose={(reply) => {
              if (!onInsert(reply.body)) return false;
              inserted.current = true;
              setOpen(false);
              return true;
            }}
          />
        )}
        {view.is === "form" && <ReplyForm reply={view.reply} body={view.body} onDone={showList} />}
        {view.is === "delete" && <DeleteReply reply={view.reply} onDone={showList} />}
      </DialogContent>
    </Dialog>
  );
}

function ReplyList({ draft, onShow, onChoose }: { draft: string; onShow: (view: View) => void; onChoose: (reply: SavedReply) => boolean }) {
  const { data: replies, isError, isFetching, refetch } = useGetSavedRepliesQuery();
  const [search, setSearch] = useState("");
  const [tooLong, setTooLong] = useState<string | null>(null);
  const wanted = fold(search);
  const shown = replies?.filter((r) => fold(r.title).includes(wanted)) ?? [];
  const failed = isError && !isFetching && !replies;
  const text = draft.trim();
  const full = (replies?.length ?? 0) >= MAX_SAVED_REPLIES;
  const announcement = useResultCountAnnouncement({
    queryKey: wanted, count: shown.length, settled: replies !== undefined, noun: { one: "reply", many: "replies" },
  });

  return (
    <div className="min-w-0 space-y-3">
      <Input
        type="search"
        value={search}
        onChange={(e) => setSearch(e.target.value)}
        placeholder="Search by title"
        aria-label="Search by title"
        autoComplete="off"
      />
      <LiveAnnouncement message={announcement} />
      {tooLong && (
        <p role="alert" className="text-sm text-destructive-text">
          &quot;{tooLong}&quot; doesn&apos;t fit: with the text already in the box, the message would pass 2,000 characters.
        </p>
      )}

      <div className="relative -mx-2 max-h-80 overflow-y-auto px-1 py-1">
        {!replies && !failed && (
          <div className="space-y-2 px-1" data-testid="replies-loading">
            {Array.from({ length: 3 }).map((_, i) => <Skeleton key={i} className="h-11 w-full" />)}
          </div>
        )}
        {failed && (
          <div className="space-y-2 px-2 py-6 text-center" role="alert">
            <p className="text-sm text-destructive-text">Couldn&apos;t load your saved replies.</p>
            <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => void refetch()}>
              <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
              Try again
            </Button>
          </div>
        )}
        {replies && shown.length === 0 && (
          <p className="px-2 py-6 text-center text-sm text-muted-foreground">
            {replies.length === 0
              ? "No saved replies yet. Save a text you send often, and everybody on the team can use it."
              : "No saved reply has that title."}
          </p>
        )}
        {shown.length > 0 && (
          <ul>
            {shown.map((reply) => (
              <li key={reply.id} className="flex items-center">
                <button
                  type="button"
                  className="min-h-11 min-w-0 flex-1 rounded-md px-2 py-1.5 text-left transition-colors hover:bg-muted/50
                             focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                  onClick={() => setTooLong(onChoose(reply) ? null : reply.title)}
                >
                  <span className="block truncate text-sm font-medium">{reply.title}</span>{" "}
                  <span className="block truncate text-xs text-muted-foreground">{reply.body}</span>
                </button>
                {reply.canEdit && (
                  <>
                    <IconButton label={`Edit "${reply.title}"`} onClick={() => onShow({ is: "form", reply })}><Pencil aria-hidden="true" /></IconButton>
                    <IconButton label={`Delete "${reply.title}"`} onClick={() => onShow({ is: "delete", reply })}><Trash2 aria-hidden="true" /></IconButton>
                  </>
                )}
              </li>
            ))}
          </ul>
        )}
      </div>

      {full ? (
        <p className="text-sm text-muted-foreground">
          You have {MAX_SAVED_REPLIES} saved replies, the most a studio can keep. Delete one to add another.
        </p>
      ) : replies && (
        <div className="flex flex-wrap gap-2">
          <Button type="button" variant="outline" className="h-11 gap-1.5" onClick={() => onShow({ is: "form" })}>
            <Plus aria-hidden="true" className="h-4 w-4" />
            New reply
          </Button>
          {text && <Button type="button" variant="outline" className="h-11" onClick={() => onShow({ is: "form", body: text })}>Save as reply</Button>}
        </div>
      )}
    </div>
  );
}

function IconButton({ label, onClick, children }: { label: string; onClick: () => void; children: React.ReactNode }) {
  return (
    <Button type="button" variant="ghost" size="icon" aria-label={label} className="h-11 w-11 shrink-0 [&_svg]:size-4" onClick={onClick}>
      {children}
    </Button>
  );
}

function ReplyForm({ reply, body = "", onDone }: { reply?: SavedReply; body?: string; onDone: () => void }) {
  const [create] = useCreateSavedReplyMutation();
  const [update] = useUpdateSavedReplyMutation();
  const [problem, setProblem] = useState<string | null>(null);
  const { register, handleSubmit, setFocus, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { title: reply?.title ?? "", body: reply?.body ?? body },
  });
  useEffect(() => setFocus("title"), [setFocus]);

  async function save(values: FormValues) {
    setProblem(null);
    try {
      await (reply ? update({ id: reply.id, ...values }) : create(values)).unwrap();
      onDone();
    } catch (e) {
      setProblem(apiErrorBody(e)?.message ?? "Couldn't save the reply. Try again.");
    }
  }

  return (
    <form noValidate className="min-w-0 space-y-3" onSubmit={(e) => void handleSubmit(save)(e)}>
      <div className="space-y-1.5">
        <Label htmlFor="reply-title">Title</Label>
        <Input
          id="reply-title"
          maxLength={MAX_REPLY_TITLE_LENGTH}
          autoComplete="off"
          aria-invalid={errors.title ? true : undefined}
          aria-describedby={errors.title ? "reply-title-error" : undefined}
          {...register("title")}
        />
        {errors.title && <p id="reply-title-error" role="alert" className="text-xs text-destructive-text">{errors.title.message}</p>}
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="reply-body">Text</Label>
        <Textarea
          id="reply-body"
          rows={6}
          maxLength={MAX_MESSAGE_LENGTH}
          aria-invalid={errors.body ? true : undefined}
          aria-describedby={errors.body ? "reply-body-error" : undefined}
          {...register("body")}
        />
        {errors.body && <p id="reply-body-error" role="alert" className="text-xs text-destructive-text">{errors.body.message}</p>}
      </div>
      {problem && <p role="alert" className="text-sm text-destructive-text">{problem}</p>}
      <div className="flex justify-end gap-2">
        <Button type="button" variant="outline" className="h-11" onClick={onDone}>Cancel</Button>
        <Button type="submit" className="h-11 gap-1.5" disabled={isSubmitting}>
          {isSubmitting && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          Save
        </Button>
      </div>
    </form>
  );
}

function DeleteReply({ reply, onDone }: { reply: SavedReply; onDone: () => void }) {
  const [remove, { isLoading }] = useDeleteSavedReplyMutation();
  const [failed, setFailed] = useState(false);
  const cancelRef = useRef<HTMLButtonElement>(null);
  useEffect(() => cancelRef.current?.focus(), []);

  async function confirm() {
    setFailed(false);
    try {
      await remove(reply.id).unwrap();
      onDone();
    } catch {
      setFailed(true);
    }
  }

  return (
    <div className="min-w-0 space-y-3">
      <p className="text-sm wrap-anywhere">&quot;{reply.title}&quot; goes from the whole studio&apos;s list. Messages already sent with it stay.</p>
      {failed && <p role="alert" className="text-sm text-destructive-text">Couldn&apos;t delete the reply. Try again.</p>}
      <div className="flex justify-end gap-2">
        <Button ref={cancelRef} type="button" variant="outline" className="h-11" onClick={onDone}>Cancel</Button>
        <Button type="button" variant="destructive" className="h-11 gap-1.5" disabled={isLoading} onClick={() => void confirm()}>
          {isLoading && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          Delete
        </Button>
      </div>
    </div>
  );
}
