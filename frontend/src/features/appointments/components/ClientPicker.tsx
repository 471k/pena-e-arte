import { useEffect, useId, useState, type KeyboardEvent } from "react";
import { Loader2, RotateCw, UserPlus } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { cn } from "@/shared/utils/cn";
import { useDebouncedValue } from "@/shared/hooks/useDebouncedValue";
import { useResultCountAnnouncement } from "@/shared/hooks/useResultCountAnnouncement";
import { useGetClientsQuery, type ClientResponse } from "@/features/clients/clientsApi";
import { clientName } from "@/features/clients/clientName";
import { FieldLabel } from "./FieldLabel";

/** How many clients the list shows; more words narrow it down. */
const SHOWN = 8;
const DEBOUNCE_MS = 250;

/** Clients who can be booked, the newest first: whoever has just been added is the one being booked. */
function bookable(clients: ClientResponse[]): ClientResponse[] {
  return clients
    .filter((c) => !c.archivedAt && !c.erasureRequestedAt)
    .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt));
}

interface ClientPickerProps {
  id:          string;
  value:       ClientResponse | null;
  onChange:    (client: ClientResponse | null) => void;
  onNewClient: () => void;
  error:       string | null;
}

/**
 * Finds a client by name, email or phone: an ARIA combobox with a list (https://www.w3.org/WAI/ARIA/apg/patterns/combobox/).
 * ↑/↓ move, Enter chooses, Esc closes the list. The box holds the chosen client's name; changing it takes the choice back,
 * so what is written there and who is booked can't differ.
 */
export function ClientPicker({ id, value, onChange, onNewClient, error }: ClientPickerProps) {
  const listId = useId();
  const [text, setText] = useState("");
  const [open, setOpen] = useState(false);
  const [activeIndex, setActiveIndex] = useState(-1);
  const [byKeyboard, setByKeyboard] = useState(false);

  const term = value ? "" : text.trim();
  const search = useDebouncedValue(term, DEBOUNCE_MS);
  const { currentData, isFetching, isError, refetch } = useGetClientsQuery(search ? { search } : undefined);
  const caughtUp = search === term && currentData !== undefined && !isFetching;

  const matches = bookable(currentData ?? []);
  const options = matches.slice(0, SHOWN);
  const more = matches.length - options.length;
  const noClientsYet = caughtUp && term === "" && matches.length === 0;
  const listOpen = open && !value && options.length > 0;
  const active = listOpen && activeIndex < options.length ? activeIndex : -1;
  const optionId = (index: number): string => `${listId}-${index}`;
  const activeId = active >= 0 ? optionId(active) : undefined;

  // Nobody should choose a client they can't see. Not for the mouse: the list would move under it.
  useEffect(() => {
    if (byKeyboard && activeId) document.getElementById(activeId)?.scrollIntoView?.({ block: "nearest" });
  }, [byKeyboard, activeId]);

  const announcement = useResultCountAnnouncement({
    queryKey: search,
    count:    matches.length,
    settled:  caughtUp && !value,
    noun:     { one: "client", many: "clients" },
  });

  function type(next: string) {
    setText(next);
    if (value) onChange(null);
    setOpen(true);
    setActiveIndex(-1);
  }

  function choose(client: ClientResponse) {
    setText("");
    setOpen(false);
    setActiveIndex(-1);
    onChange(client);
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      if (value || options.length === 0) return;
      event.preventDefault();
      setOpen(true);
      setByKeyboard(true);
      const step = event.key === "ArrowDown" ? 1 : -1;
      setActiveIndex(active === -1 ? (step === 1 ? 0 : options.length - 1) : (active + step + options.length) % options.length);
      return;
    }
    if (event.key === "Enter" && listOpen) {
      // Never sends the form from an open list, also when nothing is marked yet.
      event.preventDefault();
      if (active >= 0) choose(options[active]);
      return;
    }
    if (event.key === "Escape" && listOpen) {
      event.preventDefault();
      setOpen(false);
      setActiveIndex(-1);
    }
  }

  return (
    <div className="space-y-1.5">
      <FieldLabel htmlFor={id} required>Client</FieldLabel>
      <div className="relative">
        <Input
          id={id}
          type="text"
          role="combobox"
          aria-expanded={listOpen}
          aria-controls={listId}
          aria-autocomplete="list"
          aria-activedescendant={activeId}
          aria-invalid={error ? true : undefined}
          aria-describedby={`${id}-hint${error ? ` ${id}-error` : ""}`}
          autoComplete="off"
          autoCorrect="off"
          spellCheck={false}
          maxLength={200}
          placeholder="Name, email or phone"
          value={value ? clientName(value) : text}
          onChange={(e) => type(e.target.value)}
          onKeyDown={onKeyDown}
          onFocus={() => setOpen(true)}
          onClick={() => setOpen(true)}
          onBlur={() => { setOpen(false); setActiveIndex(-1); }}
          className="pr-9"
        />
        {isFetching && !value && (
          <Loader2 className="absolute right-3 top-3 h-4 w-4 animate-spin text-muted-foreground" aria-hidden="true" />
        )}
        <div
          hidden={!listOpen}
          className="absolute inset-x-0 top-full z-30 mt-1 max-h-[min(22rem,50vh)] overflow-y-auto rounded-md border border-border bg-popover py-1 text-popover-foreground shadow-lg"
        >
          <ul id={listId} role="listbox" aria-label="Clients">
            {options.map((client, index) => (
              <li
                key={client.id}
                id={optionId(index)}
                role="option"
                aria-selected={index === active}
                // Keeps the focus in the box: a click chooses without closing the list first.
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => choose(client)}
                onMouseMove={() => { if (activeIndex !== index) { setByKeyboard(false); setActiveIndex(index); } }}
                className={cn(
                  "flex min-h-11 cursor-pointer flex-col justify-center px-3 py-1.5",
                  index === active && "bg-accent text-accent-foreground forced-colors:outline forced-colors:outline-2 forced-colors:-outline-offset-2",
                )}
              >
                <span className="text-sm font-medium [overflow-wrap:anywhere]">{clientName(client)}</span>
                <span className="text-xs text-muted-foreground [overflow-wrap:anywhere]">
                  {[client.email, client.phone].filter(Boolean).join(" · ")}
                </span>
              </li>
            ))}
          </ul>
          {more > 0 && (
            <p className="border-t border-border/40 px-3 py-2 text-xs text-muted-foreground">
              {more} more. Type a name, email or phone number to find them.
            </p>
          )}
        </div>
      </div>

      <p id={`${id}-hint`} className="text-xs text-muted-foreground [overflow-wrap:anywhere]">
        {value
          ? [value.email, value.phone].filter(Boolean).join(" · ")
          : noClientsYet
            ? "You have no clients yet. Add the first one with \"New client\"."
            : caughtUp && term !== "" && matches.length === 0
              ? `Nobody found for "${term}". Check the spelling, or add them with "New client".`
              : "The newest clients come first."}
      </p>
      <LiveAnnouncement message={announcement} />

      {isError && !isFetching && (
        <div role="alert" className="flex flex-wrap items-center gap-2">
          <p className="text-xs text-destructive-text">Couldn&apos;t load your clients. Check your connection and try again.</p>
          <Button type="button" variant="outline" size="sm" className="h-8 gap-1.5 text-xs" onClick={() => void refetch()}>
            <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
            Try again
          </Button>
        </div>
      )}
      {error && <p id={`${id}-error`} className="text-xs text-destructive-text" role="alert">{error}</p>}

      <Button type="button" variant={noClientsYet ? "default" : "outline"} size="sm" wrapLabel className="gap-1.5" onClick={onNewClient}>
        <UserPlus className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
        New client
      </Button>
    </div>
  );
}
