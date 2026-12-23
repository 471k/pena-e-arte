import { useEffect, useId, useMemo, useRef, useState } from "react";
import { Loader2, RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Textarea } from "@/shared/components/ui/textarea";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { apiErrorBody } from "@/shared/utils/apiError";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { useStudioZone } from "@/features/studios/useStudioZone";
import {
  useAddClientNoteMutation, useDeleteClientNoteMutation, useEditClientNoteMutation, useGetClientNotesInfiniteQuery, type ClientNote,
} from "../clientsApi";

/** ClientNote.MaxBodyLength on the server. */
const MAX_NOTE_LENGTH = 2000;
const COUNT_FROM = 1800;

interface ClientNotesProps {
  clientId: string;
  /** Goes up each time somebody asks to write a note from elsewhere on the page: the cursor goes into the field. */
  asks?: number;
  /** False while the client's data is being deleted: the server takes no new note then. */
  canAdd?: boolean;
}

/**
 * What the studio's team writes down about a client, for each other. The one component for it: the panel beside a
 * conversation and the client's page both show it, under their own heading.
 */
export function ClientNotes({ clientId, asks = 0, canAdd = true }: ClientNotesProps) {
  const { data, error, isError, isFetching, refetch, hasNextPage, fetchNextPage, isFetchingNextPage, isFetchNextPageError } =
    useGetClientNotesInfiniteQuery(clientId);
  const notes = useMemo(() => inOrder(data?.pages), [data]);
  const [said, setSaid] = useState("");
  const listRef = useRef<HTMLDivElement>(null);

  // For an artist, a client who isn't theirs. The same answer as for their health details, in the same words.
  if (isError && apiErrorBody(error)?.status === 404) {
    return <p className="text-sm text-muted-foreground">Team notes are shown to the client&apos;s artist and the studio owner.</p>;
  }

  return (
    <div className="space-y-4">
      {canAdd && <NewNote clientId={clientId} asks={asks} onSaved={() => setSaid("Note saved.")} onChange={() => setSaid("")} />}
      <LiveAnnouncement message={said} />

      {isError && !data && !isFetching && (
        <div role="alert" className="space-y-2">
          <p className="text-sm text-destructive-text">Couldn&apos;t load the notes.</p>
          <Button type="button" variant="outline" size="sm" className="gap-1.5 pointer-coarse:h-11" onClick={() => void refetch()}>
            <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
            Try again
          </Button>
        </div>
      )}
      {!data && (!isError || isFetching) && (
        <div className="space-y-2" data-testid="notes-loading">
          <Skeleton className="h-4 w-32" />
          <Skeleton className="h-10 w-full" />
        </div>
      )}

      {/* Takes the keyboard when the note it was in goes away. */}
      {data && (
        <div ref={listRef} tabIndex={-1} className="space-y-4 focus:outline-hidden">
          {notes.length === 0 && <p className="text-sm text-muted-foreground">No notes yet.</p>}
          {notes.length > 0 && (
            <ul className="space-y-4">
              {notes.map((note) => (
                <li key={note.id}>
                  <Note
                    clientId={clientId}
                    note={note}
                    onDeleted={() => { setSaid("Note deleted."); listRef.current?.focus(); }}
                    onEdited={() => setSaid("Note saved.")}
                  />
                </li>
              ))}
            </ul>
          )}
          {isFetchNextPageError && !isFetching && <p role="alert" className="text-sm text-destructive-text">Couldn&apos;t load older notes. Try again.</p>}
          {hasNextPage && (
            <Button type="button" variant="outline" size="sm" className="gap-1.5 pointer-coarse:h-11" disabled={isFetching} onClick={() => void fetchNextPage()}>
              {isFetchingNextPage && <Loader2 aria-hidden="true" className="h-3.5 w-3.5 animate-spin" />}
              Load older notes
            </Button>
          )}
        </div>
      )}
    </div>
  );
}

/** Each id once: a note written between two requests moves every page by one. */
function inOrder(pages: ClientNote[][] | undefined): ClientNote[] {
  return [...new Map((pages ?? []).flat().map((n) => [n.id, n])).values()];
}

function NewNote({ clientId, asks, onSaved, onChange }: { clientId: string; asks: number; onSaved: () => void; onChange: () => void }) {
  const [add, { isLoading }] = useAddClientNoteMutation();
  const [body, setBody] = useState("");
  const [problem, setProblem] = useState<string | null>(null);
  const boxRef = useRef<HTMLDivElement>(null);
  const fieldRef = useRef<HTMLTextAreaElement>(null);
  const hintId = useId();
  useEffect(() => {
    if (asks === 0) return;
    fieldRef.current?.focus();
    // A focused field is only just in view, with "Save note" still below the edge.
    boxRef.current?.scrollIntoView?.({ block: "nearest" });
  }, [asks]);

  async function save() {
    setProblem(null);
    try {
      await add({ clientId, body: body.trim() }).unwrap();
      setBody("");
      onSaved();
    } catch (e) {
      setProblem(apiErrorBody(e)?.message ?? "Couldn't save the note. Try again.");
    }
    // The button was disabled meanwhile, which takes the keyboard away from it.
    fieldRef.current?.focus();
  }

  return (
    <div ref={boxRef} className="space-y-2">
      {/* Dashed, with a button of its own in words: it must never be taken for the message box, which the client reads. */}
      <Textarea
        ref={fieldRef}
        value={body}
        onChange={(e) => { setBody(e.target.value); onChange(); }}
        aria-label="New team note"
        aria-describedby={hintId}
        placeholder="Write a note for the team"
        rows={3}
        maxLength={MAX_NOTE_LENGTH}
        className="resize-y border-dashed"
      />
      <p id={hintId} className="text-xs text-muted-foreground">
        Only the owner and this client&apos;s artists see notes. Don&apos;t write health details here: they belong in the health profile.
      </p>
      {problem && <p role="alert" className="text-sm text-destructive-text">{problem}</p>}
      <div className="flex items-center gap-3">
        <Button type="button" variant="outline" className="h-11 gap-1.5 border-dashed" disabled={isLoading || !body.trim()} onClick={() => void save()}>
          {isLoading && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          Save note
        </Button>
        <Count of={body} />
      </div>
    </div>
  );
}

function Count({ of: text }: { of: string }) {
  if (text.length < COUNT_FROM) return null;
  return <p className="text-xs text-muted-foreground tabular-nums">{text.length.toLocaleString("en-GB")} of {MAX_NOTE_LENGTH.toLocaleString("en-GB")}</p>;
}

interface NoteProps {
  clientId: string;
  note: ClientNote;
  onDeleted: () => void;
  onEdited: () => void;
}

/** The question before deleting stands in the note's own place: this also shows inside a sheet, and a dialog over it would
 *  take the page from it. */
function Note({ clientId, note, onDeleted, onEdited }: NoteProps) {
  const [doing, setDoing] = useState<"edit" | "delete" | null>(null);
  const { zone } = useStudioZone();
  const editRef = useRef<HTMLButtonElement>(null);
  const deleteRef = useRef<HTMLButtonElement>(null);
  // The button that opened the form or the question comes back when they go, and takes the keyboard again.
  const cameFrom = useRef<"edit" | "delete" | null>(null);
  useEffect(() => {
    if (doing) { cameFrom.current = doing; return; }
    (cameFrom.current === "edit" ? editRef : cameFrom.current === "delete" ? deleteRef : null)?.current?.focus();
    cameFrom.current = null;
  }, [doing]);

  const about = `${note.authorName}, ${formatStudioTime(note.createdAt, WHEN, zone)}`;
  return (
    <article aria-label={`Note by ${about}`} className="space-y-1 text-sm">
      <p className="text-xs text-muted-foreground wrap-anywhere">
        <span className="font-medium text-foreground">{note.authorName}</span> · {formatStudioTime(note.createdAt, WHEN, zone)}
        {note.editedAt && " · edited"}
      </p>
      {doing === "edit"
        ? <EditNote clientId={clientId} note={note} onCancel={() => setDoing(null)} onSaved={() => { setDoing(null); onEdited(); }} />
        : <p className="whitespace-pre-wrap wrap-anywhere">{note.body}</p>}
      {doing === "delete" && <DeleteNote clientId={clientId} noteId={note.id} onCancel={() => setDoing(null)} onDeleted={onDeleted} />}
      {!doing && (note.canEdit || note.canDelete) && (
        <div className="flex gap-4">
          {note.canEdit && <NoteAction ref={editRef} onClick={() => setDoing("edit")}>Edit</NoteAction>}
          {note.canDelete && <NoteAction ref={deleteRef} onClick={() => setDoing("delete")}>Delete</NoteAction>}
        </div>
      )}
    </article>
  );
}

const WHEN: Intl.DateTimeFormatOptions = { day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", hourCycle: "h23" };

function NoteAction({ ref, onClick, children }: { ref: React.Ref<HTMLButtonElement>; onClick: () => void; children: string }) {
  return (
    <button
      ref={ref}
      type="button"
      className="min-h-6 rounded-sm text-xs text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2
                 focus-visible:ring-ring pointer-coarse:min-h-11 pointer-coarse:min-w-11"
      onClick={onClick}
    >
      {children}
    </button>
  );
}

function EditNote({ clientId, note, onCancel, onSaved }: { clientId: string; note: ClientNote; onCancel: () => void; onSaved: () => void }) {
  const [edit, { isLoading }] = useEditClientNoteMutation();
  const [body, setBody] = useState(note.body);
  const [problem, setProblem] = useState<string | null>(null);
  const fieldRef = useRef<HTMLTextAreaElement>(null);
  useEffect(() => {
    const field = fieldRef.current;
    field?.focus();
    field?.setSelectionRange(field.value.length, field.value.length);
  }, []);

  async function save() {
    setProblem(null);
    try {
      await edit({ clientId, noteId: note.id, body: body.trim() }).unwrap();
      onSaved();
    } catch (e) {
      setProblem(apiErrorBody(e)?.message ?? "Couldn't save the note. Try again.");
      fieldRef.current?.focus();
    }
  }

  return (
    <div className="space-y-2">
      <Textarea
        ref={fieldRef}
        value={body}
        onChange={(e) => setBody(e.target.value)}
        aria-label="Edit team note"
        rows={4}
        maxLength={MAX_NOTE_LENGTH}
        className="resize-y border-dashed"
      />
      {problem && <p role="alert" className="text-sm text-destructive-text">{problem}</p>}
      <div className="flex flex-wrap items-center gap-2">
        <Button type="button" variant="outline" className="h-11 gap-1.5 border-dashed" disabled={isLoading || !body.trim()} onClick={() => void save()}>
          {isLoading && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          Save note
        </Button>
        <Button type="button" variant="ghost" className="h-11" onClick={onCancel}>Cancel</Button>
        <Count of={body} />
      </div>
    </div>
  );
}

function DeleteNote({ clientId, noteId, onCancel, onDeleted }: { clientId: string; noteId: string; onCancel: () => void; onDeleted: () => void }) {
  const [remove, { isLoading }] = useDeleteClientNoteMutation();
  const [failed, setFailed] = useState(false);
  const cancelRef = useRef<HTMLButtonElement>(null);
  const questionId = useId();
  useEffect(() => cancelRef.current?.focus(), []);

  async function confirm() {
    setFailed(false);
    try {
      await remove({ clientId, noteId }).unwrap();
      onDeleted();
    } catch {
      setFailed(true);
      cancelRef.current?.focus();
    }
  }

  return (
    <div role="group" aria-labelledby={questionId} className="space-y-2 border-l-2 border-destructive-text pl-3">
      <p id={questionId} className="font-medium">Delete this note?</p>
      {failed && <p role="alert" className="text-destructive-text">Couldn&apos;t delete the note. Try again.</p>}
      <div className="flex flex-wrap gap-2">
        <Button ref={cancelRef} type="button" variant="outline" className="h-11" onClick={onCancel}>Cancel</Button>
        <Button type="button" variant="destructive" className="h-11 gap-1.5" disabled={isLoading} onClick={() => void confirm()}>
          {isLoading && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          Delete
        </Button>
      </div>
    </div>
  );
}
