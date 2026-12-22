import { Role } from "@/shared/types/roles";
import type { ConversationResponse } from "./messaging.types";

export type ConversationFilter = "all" | "unread" | "clients" | "artists" | "closed";

interface FilterRule {
  label: string;
  /** Said when nothing is left. */
  none:  string;
  shows: (c: ConversationResponse) => boolean;
}

export const isUnread = (c: ConversationResponse): boolean => c.unreadCount > 0 || Boolean(c.isMarkedUnread);

export const FILTERS: Record<ConversationFilter, FilterRule> = {
  all:     { label: "All",     none: "No open conversations.",        shows: (c) => !c.isClosed },
  // Closed ones too: a closed conversation marked as unread is in the count on the menu, so it must be found here.
  unread:  { label: "Unread",  none: "No unread messages.",           shows: isUnread },
  clients: { label: "Clients", none: "No conversations with clients.", shows: (c) => c.otherRole === "client" && !c.isClosed },
  artists: { label: "Artists", none: "No conversations with artists.", shows: (c) => c.otherRole === "artist" && !c.isClosed },
  closed:  { label: "Closed",  none: "No closed conversations.",      shows: (c) => Boolean(c.isClosed) },
};

/** None for a client: they have a handful of conversations and can't close one. */
export function filtersFor(role: Role | null): ConversationFilter[] {
  if (role === Role.Owner) return ["all", "unread", "clients", "artists", "closed"];
  if (role === Role.Artist) return ["all", "unread", "clients", "closed"];
  return [];
}

/** The filter named in the address, or "all" for none, an unknown one and one this role doesn't have. */
export function filterFrom(param: string | null, role: Role | null): ConversationFilter {
  return filtersFor(role).find((f) => f === param) ?? "all";
}
