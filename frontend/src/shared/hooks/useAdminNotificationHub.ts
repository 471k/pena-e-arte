import { useEffect } from "react";
import { useAppDispatch } from "@/app/hooks";
import { createHubConnection } from "@/shared/signalr/createHubConnection";
import { hubBaseUrl } from "@/shared/signalr/hubBaseUrl";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { useHubAuth } from "@/shared/signalr/useHubAuth";

// Deliberately separate from useSignalR.ts (parameterized by studioId — an admin
// connection has no single tenant studio to key off for this purpose). Connects only
// /hubs/notification and does not invoke JoinStudio: the server-side conditional
// auto-join in NotificationHub.OnConnectedAsync handles group membership for admins.
export function useAdminNotificationHub() {
  // RT4: keyed on who is signed in; reconnects with the current token (useHubAuth).
  const { identity, accessToken } = useHubAuth();
  const dispatch = useAppDispatch();

  useEffect(() => {
    if (!identity) return;

    // Direct to the local backend only for a dev browser on this machine; relative otherwise (see hubBaseUrl).
    const hubBase = hubBaseUrl();

    const connection = createHubConnection(`${hubBase}/hubs/notification`, accessToken);

    // See useSignalR.ts: a single-expression arrow handler implicitly returns
    // dispatch's return value, which SignalR tries to send back as an invocation
    // result the server never asked for — block bodies only.
    // The bell's badge is the server's unread count (RT3): a push only makes it ask again.
    connection.on("NotificationReceived", () => {
      dispatch(notificationsApi.util.invalidateTags(["NotificationLog", "NotificationUnreadCount"]));
    });

    const start = connection.start().catch(() => {});

    return () => {
      void start.finally(() => connection.stop());
    };
  }, [identity, accessToken, dispatch]);
}
