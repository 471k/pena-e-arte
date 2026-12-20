import type { FieldErrors, FieldValues } from "react-hook-form";
import { REGISTER_COPY } from "./registerCopy";

export interface SummaryItem {
  message: string;
  /** The id of the control to fix. */
  target: string;
}

/** A new object each time a button finds something wrong, which is what moves the focus to the box again. */
export type Summary = { items: SummaryItem[] } | { serverError: string };

/** The form's errors as links, in the order the fields stand on the page. */
export function summarize<Values extends FieldValues>(
  errors: FieldErrors<Values>,
  fields: ReadonlyArray<readonly [field: keyof Values & string, target: string]>,
): Summary {
  const items: SummaryItem[] = [];
  for (const [field, target] of fields) {
    const message = (errors[field] as { message?: string } | undefined)?.message;
    // The map's latitude and longitude share one message and one control.
    if (message && !items.some((item) => item.target === target)) items.push({ message, target });
  }
  return { items };
}

export function serverMessage(err: unknown): string {
  if (typeof err !== "object" || err === null || !("data" in err)) return "Unable to reach the server. Please try again.";
  const data = (err as { data?: { message?: string; detail?: string } }).data;
  return data?.message ?? data?.detail ?? "Registration failed. Please try again.";
}

/**
 * A refusal of the studio sign-up. Some are about the account step, so they link back to the field there. The API has
 * no code for them (it passes on ASP.NET Identity's sentences), so they are told apart by their text; one that stops
 * matching is shown as it came, without a link.
 */
export function studioServerSummary(err: unknown): Summary {
  const message = serverMessage(err);
  if (/is already taken/i.test(message)) return { items: [{ message: REGISTER_COPY.emailTaken, target: "email" }] };
  if (/^Passwords? must/i.test(message)) return { items: [{ message, target: "password" }] };
  if (/sign in with (Google|Apple) again/.test(message)) return { items: [{ message, target: "email" }] };
  return { serverError: message };
}
