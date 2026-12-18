import { AppointmentStatus } from "../appointment.types";

/**
 * The five status shapes (REDESIGN-INK D13), shared by the owner's day timeline (P3) and the artist's Today (P4).
 * Status is carried by shape as well as colour, and every block also says it in words, so it reads in forced colours,
 * in greyscale and to a screen reader. Contrast (After Hours tokens, light / dark, on the canvas):
 *   Requested  2px dashed outline + text in --color-link        7.36 / 9.82 (text and outline)
 *   Confirmed  solid --color-foreground, text --color-background 15.87 / 15.87
 *   Completed  1px --color-border outline over dotwork           3.99 / 4.46 (outline); text on a --color-background chip 15.87
 *   Cancelled  1px dashed --color-border outline, struck through 3.99 / 4.46; text --color-muted-foreground 5.76 / 8.82
 *   No show    2px --color-warning-text outline + circle-slash   6.30 / 11.26
 * The dotwork texture is decorative (`.status-dotwork` in index.css: ink dots on light, ivory on dark, none in forced
 * colours, where the word carries it).
 */

/** The word every block shows. "Pending" is said "Requested" everywhere the client or the studio reads it. */
export const STATUS_WORD: Record<AppointmentStatus, string> = {
  [AppointmentStatus.Pending]:   "Requested",
  [AppointmentStatus.Confirmed]: "Confirmed",
  [AppointmentStatus.Completed]: "Completed",
  [AppointmentStatus.Cancelled]: "Cancelled",
  [AppointmentStatus.NoShow]:    "No show",
};

/** The order the key lists them in. */
export const STATUS_KEY_ORDER: readonly AppointmentStatus[] = [
  AppointmentStatus.Pending,
  AppointmentStatus.Confirmed,
  AppointmentStatus.Completed,
  AppointmentStatus.Cancelled,
  AppointmentStatus.NoShow,
];

/** The block's outline, fill and text colour. The outline-only shapes are filled with the canvas, so the hour rules behind
 *  a timeline never run through their text. */
export function statusShapeClass(status: AppointmentStatus): string {
  switch (status) {
    case AppointmentStatus.Pending:   return "border-2 border-dashed border-link bg-background text-link";
    case AppointmentStatus.Confirmed: return "border border-foreground bg-foreground text-background";
    case AppointmentStatus.Completed: return "status-dotwork border border-border text-foreground";
    case AppointmentStatus.Cancelled: return "border border-dashed border-border bg-background text-muted-foreground";
    case AppointmentStatus.NoShow:    return "border-2 border-warning-text bg-background text-foreground";
  }
}

/** Text inside a Completed block sits on a chip of the canvas colour, so the dots never run under the letters. */
export function statusTextClass(status: AppointmentStatus): string {
  return status === AppointmentStatus.Completed ? "w-fit max-w-full rounded-sm bg-background px-1" : "";
}

/** The client's name: struck through when the booking was cancelled. */
export function statusNameClass(status: AppointmentStatus): string {
  return status === AppointmentStatus.Cancelled ? "line-through" : "";
}
