import type { FeedbackStatus, SupportCategory, SupportReader, SupportSource } from "./feedback.types";

/** How a report's fields read to whoever answers it: the TattooOS team, and a studio's owner. */
export const STATUS_BADGE: Record<FeedbackStatus, string> = {
  Open:      "bg-blue-500/15 text-info-text",
  Reviewing: "bg-amber-500/10 text-warning-text",
  Resolved:  "bg-green-500/10 text-success-text",
  Dismissed: "bg-muted text-muted-foreground",
};

export const CATEGORY_LABEL: Record<SupportCategory, string> = {
  Studio:   "A booking or the studio",
  Platform: "How the app works",
  Account:  "Their account or signing in",
  Other:    "Something else",
};

export const READER_LABEL: Record<SupportReader, string> = {
  PlatformAdmin: "TattooOS team",
  StudioOwner:   "The studio's owner",
};

export const SOURCE_LABEL: Record<SupportSource, string> = {
  Form:      "Form",
  Assistant: "Chat with the assistant",
  Guest:     "Visitor",
};

export function formatDay(date: string): string {
  return new Date(date).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}
