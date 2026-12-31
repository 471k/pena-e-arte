/** A day as the reader's own clock has it: these dates say when something was done, not where in a studio's day it lies. */
export const signedInOn = (iso: string): string =>
  new Date(iso).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
