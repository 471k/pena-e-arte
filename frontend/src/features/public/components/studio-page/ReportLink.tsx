/** "Report this studio" and "Report this artist": the quietest thing on the page, for signed-in clients only. */
export function ReportLink({ onClick, children }: { onClick: () => void; children: string }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className="inline-flex min-h-11 items-center rounded-sm text-sm text-muted-foreground underline underline-offset-4
                 transition-colors hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
    >
      {children}
    </button>
  );
}
