import { useCallback, useEffect, useRef, useState } from "react";
import { Link } from "react-router-dom";
import { Bell } from "lucide-react";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { toggleInbox } from "../notificationsSlice";
import {
  useGetNotificationsQuery,
  useGetUnreadNotificationCountQuery,
  useMarkNotificationsSeenMutation,
} from "../notificationsApi";
import { ChannelBadge } from "./ChannelBadge";
import { formatDate, stripHtml } from "../notification.utils";
import { NotificationDetailModal } from "./NotificationDetailModal";
import { useClickOutside } from "@/shared/hooks/useClickOutside";
import { useEscapeKey }    from "@/shared/hooks/useEscapeKey";
import type { NotificationLogResponse } from "../notification.types";

const MAX_RECENT = 5;

export function NotificationBell() {
  const dispatch     = useAppDispatch();
  const isOpen       = useAppSelector((s) => s.notifications.isInboxOpen);
  const impersonating = useAppSelector((s) => Boolean(s.auth.impersonation));
  const containerRef = useRef<HTMLDivElement>(null);
  const [selectedLog, setSelectedLog] = useState<NotificationLogResponse | null>(null);

  // The badge is the server's count of the caller's own unseen rows (RT3). A realtime push or a
  // reconnect invalidates it; nothing here counts pushes.
  const { data: unread } = useGetUnreadNotificationCountQuery();
  const unreadCount: number = unread?.count ?? 0;
  const [markSeen] = useMarkNotificationsSeenMutation();

  // Only fetch once the panel is actually opened — no point polling this on every page.
  const { data: logs, isLoading, isError } = useGetNotificationsQuery({}, { skip: !isOpen });
  const recent = logs?.slice(0, MAX_RECENT) ?? [];

  // Opening the panel counts as "seen": the server moves the user's marker and the badge clears.
  // Not while support staff impersonate the studio: looking must not clear the owner's badge (the
  // server refuses the write anyway).
  useEffect(() => {
    if (isOpen && !impersonating) void markSeen();
  }, [isOpen, impersonating, markSeen]);

  const closeInbox = useCallback(() => { if (isOpen) dispatch(toggleInbox()); }, [isOpen, dispatch]);

  useClickOutside(containerRef, isOpen, closeInbox);
  useEscapeKey(isOpen, closeInbox);

  return (
    <div className="relative" ref={containerRef}>
      <button
        type="button"
        onClick={() => dispatch(toggleInbox())}
        aria-label={unreadCount > 0 ? `View notifications, ${unreadCount} unread` : "View notifications"}
        aria-expanded={isOpen}
        title="Notifications"
        data-tour="artist-notifications-bell"
        className="relative h-8 w-8 flex items-center justify-center rounded-md text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
      >
        <Bell className="h-4 w-4" />
        {unreadCount > 0 && (
          <span className="absolute -top-1 -right-1 flex h-4 min-w-4 items-center justify-center rounded-full bg-destructive px-1 text-[10px] font-semibold leading-none text-destructive-foreground">
            {unreadCount > 9 ? "9+" : unreadCount}
          </span>
        )}
      </button>

      {isOpen && (
        // Below sm the panel is pinned to the header's edges (16px in, at most w-80, right-aligned) instead of
        // the bell's right edge: the bell sits left of the account menu, so a bell-anchored w-80 started 416px
        // off-screen on a 320px phone at 200% text. top-auto keeps it just under the bell (its static position).
        // The header is the containing block (its @container is layout containment), so the edges are the
        // header's, which spans the window.
        <div className="absolute right-0 top-full mt-2 w-80 rounded-md border bg-background shadow-lg z-[1100] max-sm:fixed max-sm:top-auto max-sm:left-[16px] max-sm:right-[16px] max-sm:ml-auto max-sm:w-auto max-sm:max-w-80">
          <div className="px-3 py-2 border-b">
            <span className="text-sm font-medium">Notifications</span>
          </div>

          <div className="max-h-80 overflow-y-auto">
            {isLoading && (
              <p className="px-3 py-6 text-center text-xs text-muted-foreground">Loading…</p>
            )}

            {isError && (
              <p className="px-3 py-6 text-center text-xs text-destructive-text">
                Failed to load notifications.
              </p>
            )}

            {!isLoading && !isError && recent.length === 0 && (
              <p className="px-3 py-6 text-center text-xs text-muted-foreground">
                No notifications yet.
              </p>
            )}

            {!isLoading && !isError && recent.map((log) => (
              <button
                key={log.id}
                type="button"
                className="w-full text-left px-3 py-2 border-b last:border-b-0 space-y-1 hover:bg-muted/50 transition-colors"
                onClick={() => {
                  dispatch(toggleInbox());
                  setSelectedLog(log);
                }}
                aria-label={`View notification: ${log.subject ?? log.channel}`}
              >
                <div className="flex items-center gap-2 flex-wrap">
                  <ChannelBadge channel={log.channel} />
                  {log.subject && (
                    <p className="text-xs font-medium truncate">{log.subject}</p>
                  )}
                </div>
                <p className="text-xs text-muted-foreground line-clamp-2">
                  {stripHtml(log.body)}
                </p>
                <p className="text-[10px] text-muted-foreground">
                  {log.sentAt ? formatDate(log.sentAt) : formatDate(log.createdAt)}
                </p>
              </button>
            ))}
          </div>

          <Link
            to="/notifications"
            onClick={() => dispatch(toggleInbox())}
            className="block px-3 py-2 text-center text-xs text-link hover:bg-muted transition-colors border-t"
          >
            View all
          </Link>
        </div>
      )}
      <NotificationDetailModal
        log={selectedLog}
        onClose={() => setSelectedLog(null)}
      />
    </div>
  );
}
