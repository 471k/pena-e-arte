import { useRef, useState } from "react";
import { toast } from "sonner";
import { Loader2, RotateCw } from "lucide-react";
import { Dialog, DialogContent, DialogHeader, DialogTitle } from "@/shared/components/ui/dialog";
import { Avatar, AvatarFallback } from "@/shared/components/ui/avatar";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { InitialsGlyph } from "@/shared/components/InitialsGlyph";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useCoarsePointer } from "@/shared/hooks/useCoarsePointer";
import { useResultCountAnnouncement } from "@/shared/hooks/useResultCountAnnouncement";
import { useGetContactsQuery, useCreateConversationMutation } from "../messagingApi";
import { initials } from "../initials";
import { roleLabel } from "../roleLabel";

const MAX_SHOWN = 50;

/** Case and accents don't count: "koci" finds "Koçi". */
const fold = (text: string): string => text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase().trim();

interface NewConversationDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  onConversationSelected: (conversationId: string) => void;
}

export function NewConversationDialog({ open, onOpenChange, onConversationSelected }: NewConversationDialogProps) {
  const touch = useCoarsePointer();
  const titleRef = useRef<HTMLHeadingElement>(null);
  const openerRef = useRef<Element | null>(null);
  const picked = useRef(false);
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent
        aria-describedby={undefined}
        // On a touch screen the cursor in the search field would raise the keyboard over the list.
        onOpenAutoFocus={(e) => {
          openerRef.current = document.activeElement;
          picked.current = false;
          if (!touch) return;
          e.preventDefault();
          titleRef.current?.focus();
        }}
        // Radix gives the focus back to a DialogTrigger; this dialog has none, and it would be lost. After picking a
        // name the conversation takes it (ConversationThread), except on a touch screen wide enough for both.
        onCloseAutoFocus={(e) => {
          e.preventDefault();
          if (picked.current && !touch) return;
          if (document.activeElement === document.body && openerRef.current instanceof HTMLElement) openerRef.current.focus();
        }}
      >
        <DialogHeader>
          <DialogTitle ref={titleRef} tabIndex={-1} className="focus:outline-hidden">New message</DialogTitle>
        </DialogHeader>
        {/* Its own component, mounted with the dialog, so a search doesn't outlive it. */}
        <ContactPicker
          onPicked={(conversationId) => {
            picked.current = true;
            onConversationSelected(conversationId);
            onOpenChange(false);
          }}
        />
      </DialogContent>
    </Dialog>
  );
}

function ContactPicker({ onPicked }: { onPicked: (conversationId: string) => void }) {
  const { data: contacts, isError, isFetching, refetch } = useGetContactsQuery();
  const [createConversation] = useCreateConversationMutation();
  const [pendingUserId, setPendingUserId] = useState<string | null>(null);
  const [search, setSearch] = useState("");

  const wanted = fold(search);
  const matches = contacts?.filter((c) => fold(c.displayName).includes(wanted)) ?? [];
  const shown = matches.slice(0, MAX_SHOWN);
  const failed = isError && !isFetching && !contacts;
  const announcement = useResultCountAnnouncement({
    queryKey: wanted, count: matches.length, settled: contacts !== undefined, noun: { one: "person", many: "people" },
  });

  async function pick(userId: string, existingConversationId: string | null) {
    // Selecting a contact we already have a thread with navigates straight to it — no
    // point round-tripping to the server for an answer already known client-side.
    if (existingConversationId) {
      onPicked(existingConversationId);
      return;
    }
    setPendingUserId(userId);
    try {
      const conversation = await createConversation({ recipientUserId: userId }).unwrap();
      onPicked(conversation.id);
    } catch {
      toast.error("Failed to start conversation.");
    } finally {
      setPendingUserId(null);
    }
  }

  return (
    <div className="min-w-0 space-y-3">
      <Input
        type="search"
        value={search}
        onChange={(e) => setSearch(e.target.value)}
        placeholder="Search by name"
        aria-label="Search by name"
        autoComplete="off"
      />
      <LiveAnnouncement message={announcement} />

      <div className="relative -mx-2 max-h-80 overflow-y-auto px-1 py-1">
        {!contacts && !failed && (
          <div className="space-y-2 px-1" data-testid="contacts-loading">
            {Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-11 w-full" />)}
          </div>
        )}

        {/* Not being able to load them is not the same as having nobody to write to (C6). */}
        {failed && (
          <div className="space-y-2 px-2 py-6 text-center" role="alert">
            <p className="text-sm text-destructive-text">Couldn&apos;t load your contacts.</p>
            <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => void refetch()}>
              <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
              Try again
            </Button>
          </div>
        )}

        {contacts && matches.length === 0 && (
          <p className="px-2 py-6 text-center text-sm text-muted-foreground">
            {contacts.length === 0 ? "No one available to message yet." : "No one matches that name."}
          </p>
        )}

        {shown.map((c) => (
          <button
            key={c.userId}
            type="button"
            disabled={pendingUserId !== null}
            onClick={() => void pick(c.userId, c.existingConversationId)}
            className="flex min-h-11 w-full items-center gap-3 rounded-md px-2 py-1.5 text-left transition-colors hover:bg-muted/50
                       focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring disabled:opacity-50"
          >
            <Avatar className="h-8 w-8">
              <AvatarFallback><InitialsGlyph initials={initials(c.displayName)} /></AvatarFallback>
            </Avatar>
            <span className="block min-w-0 flex-1">
              <span className="block truncate text-sm font-medium">{c.displayName}</span>{" "}
              <span className="block text-xs text-muted-foreground">{roleLabel(c.role)}</span>
            </span>
            {pendingUserId === c.userId && <Loader2 aria-hidden="true" className="h-4 w-4 animate-spin" />}
          </button>
        ))}

        {matches.length > MAX_SHOWN && (
          <p className="px-2 py-3 text-center text-xs text-muted-foreground">
            Showing {MAX_SHOWN} of {matches.length}. Type a name to narrow it down.
          </p>
        )}
      </div>
    </div>
  );
}
