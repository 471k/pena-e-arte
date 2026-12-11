/** The look of the small buttons in a chart's header: the currency switch and the month range. */
export function chartButtonClass(active: boolean) {
  return `text-[11px] px-2 py-0.5 rounded transition-colors ${
    active
      ? "bg-primary text-primary-foreground"
      : "text-muted-foreground hover:text-foreground hover:bg-muted"
  }`;
}
