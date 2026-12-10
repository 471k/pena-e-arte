/** PB5: hh:mm (24-hour) in the viewer's own time zone, for the Health page's "Updated hh:mm". */
export function formatClock(iso: string): string {
  return new Date(iso).toLocaleTimeString("en-GB", { hour: "2-digit", minute: "2-digit" });
}
