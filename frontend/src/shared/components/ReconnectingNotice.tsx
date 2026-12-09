/**
 * The quiet "Reconnecting…" notice (RT3): shown by a studio layout once its live connection has been
 * down for 10 seconds (useSignalR), gone as soon as it is back. Small, in a corner, and it never takes
 * a click: the page underneath keeps working, and the data refreshes on its own after the reconnect.
 * Rendered only while visible, so it adds no live region to the page the rest of the time.
 */
export function ReconnectingNotice({ visible }: { visible: boolean }) {
  if (!visible) return null;

  return (
    <div
      role="status"
      className="pointer-events-none fixed bottom-4 left-4 z-50 flex items-center gap-1.5 rounded-full border bg-background px-3 py-1 text-xs text-muted-foreground shadow-sm"
    >
      <span className="h-1.5 w-1.5 rounded-full bg-amber-500" aria-hidden="true" />
      Reconnecting…
    </div>
  );
}
