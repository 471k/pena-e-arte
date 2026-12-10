import { useEffect, useState } from "react";
import type { HubConnection } from "@microsoft/signalr";
import { useAppDispatch } from "@/app/hooks";
import { createHubConnection } from "@/shared/signalr/createHubConnection";
import { hubBaseUrl } from "@/shared/signalr/hubBaseUrl";
import { keepConnected, type KeptConnection } from "@/shared/signalr/keepConnected";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { designsApi } from "@/features/designs/designsApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { useHubAuth } from "@/shared/signalr/useHubAuth";

/** How long a studio hub may be down before the quiet "Reconnecting…" notice shows (RT3). */
export const RECONNECTING_NOTICE_DELAY_MS = 10_000;

/**
 * Starts one studio hub connection, keeps it open (keepConnected: reconnects forever, and retries a first
 * start that failed) and joins the studio's group every time it connects.
 *
 * A studio group belongs to the connection, not to the person. When the connection drops (the API
 * restarts for a deploy, the laptop sleeps, the network changes), SignalR reconnects by itself with
 * a NEW connection, which is in no group: without joining again the tab stays connected and hears
 * nothing. The server picks the group from the signed-in role each time (StudioGroups.ResolveAudience),
 * so joining again needs only the studio id.
 *
 * Events sent while the connection was down are gone, so after a re-join `refetchMissed` refreshes
 * what this hub's events would have refreshed. It runs after the join (an event between the
 * reconnect and the join is also lost) and also when the join fails (fresh data is still right).
 */
function startStudioHub(
  connection: HubConnection,
  studioId: string,
  refetchMissed: () => void,
  onStatus: (up: boolean) => void,
): KeptConnection {
  return keepConnected(connection, {
    onStatus,
    onConnected: (again) => {
      const join: Promise<unknown> = connection.invoke("JoinStudio", studioId).catch(() => {});
      return again ? join.then(refetchMissed) : join;
    },
  });
}

/**
 * Tracks which studio hubs are down and reports a long outage: true once any hub has been down for
 * RECONNECTING_NOTICE_DELAY_MS without a break, false as soon as every hub is up again. A blip shorter
 * than that (a deploy's restart usually is) shows nothing.
 */
function trackOutage(report: (longOutage: boolean) => void) {
  const down = new Set<string>();
  let timer: ReturnType<typeof setTimeout> | undefined;

  return {
    status(hub: string, up: boolean): void {
      if (up) {
        down.delete(hub);
        if (down.size > 0) return;
        if (timer !== undefined) clearTimeout(timer);
        timer = undefined;
        report(false);
        return;
      }
      down.add(hub);
      if (timer === undefined) {
        timer = setTimeout(() => { report(true); }, RECONNECTING_NOTICE_DELAY_MS);
      }
    },
    dispose(): void {
      if (timer !== undefined) clearTimeout(timer);
    },
  };
}

/**
 * The studio's live connection for a layout. Returns `reconnecting`: true while a studio hub has been
 * disconnected for 10 seconds or more, for the layout's quiet "Reconnecting…" notice.
 */
export function useSignalR(studioId: string | null | undefined): { reconnecting: boolean } {
  // RT4: keyed on who is signed in, not on the token: a renewal keeps the connections, which reconnect with the
  // current token (useHubAuth) when the server closes them at their token's expiry, and join the studio again.
  const { identity, accessToken } = useHubAuth();
  const dispatch = useAppDispatch();
  const [longOutage, setLongOutage] = useState(false);

  useEffect(() => {
    if (!studioId || !identity) return;

    // Direct to the local backend only for a dev browser on this machine; relative otherwise (see hubBaseUrl).
    const hubBase = hubBaseUrl();

    function buildConnection(path: string) {
      return createHubConnection(`${hubBase}${path}`, accessToken);
    }

    // The server decides what each connection hears from its role (StudioGroups.ResolveAudience):
    // an owner gets every event with its payload; an artist gets the payload of most schedule,
    // payment and design events below (RealtimeNotifier.ArtistPayloadEvents) and the name of the rest,
    // and for a notification its id and time only; a client gets the event names only, and for a
    // notification its id and time. So the handlers below never read
    // a payload beyond that: they invalidate tags, and each role's own API reads return what that
    // person may see.
    const scheduleConn = buildConnection("/hubs/schedule");
    const designConn   = buildConnection("/hubs/design");
    const notifConn    = buildConnection("/hubs/notification");

    // Every handler below must have a block body. A single-expression arrow function
    // (`() => dispatch(...)`) implicitly returns dispatch's return value, which SignalR's
    // client then tries to send back to the server as an invocation *result* — but these
    // are fire-and-forget server-to-client pushes the server never asked for a result on.
    // That mismatch doesn't just log a warning: it has been observed to disrupt processing
    // of the next message on the same connection, silently dropping it client-side.
    //
    // Every appointment screen (the lists, the calendar, the appointment page, owner home, the
    // artist's day, the client's bookings) reads the "Appointment" tag, so each appointment event
    // refreshes them all. A new booking (AppointmentCreated) also refreshes the client lists: a guest
    // booking creates the client (CreateGuestAppointmentCommand), and the staff Clients list should show
    // them without a reload. Staff and clients refetch through their own API reads, so the name is
    // enough. A reschedule (AppointmentUpdated) and an artist assignment (AppointmentArtistAssigned)
    // reach artists and clients as the name only, which is all these handlers use.
    const refreshAppointments = () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); };
    scheduleConn.on("AppointmentCreated",        () => {
      refreshAppointments();
      dispatch(clientsApi.util.invalidateTags(["Client"]));
    });
    scheduleConn.on("AppointmentConfirmed",      () => { refreshAppointments(); });
    scheduleConn.on("AppointmentCompleted",      () => { refreshAppointments(); });
    scheduleConn.on("AppointmentNoShow",         () => { refreshAppointments(); });
    scheduleConn.on("AppointmentCancelled",      () => { refreshAppointments(); });
    scheduleConn.on("AppointmentUpdated",        () => { refreshAppointments(); });
    scheduleConn.on("AppointmentArtistAssigned", () => { refreshAppointments(); });
    scheduleConn.on("DepositCaptured",      () => {
      dispatch(paymentsApi.util.invalidateTags(["Payment"]));
      refreshAppointments();
    });
    // A booking with a card deposit creates its payment row: the staff payment list shows it as pending.
    scheduleConn.on("PaymentIntentCreated", () => { dispatch(paymentsApi.util.invalidateTags(["Payment"])); });
    scheduleConn.on("PaymentAuthorized",    () => { dispatch(paymentsApi.util.invalidateTags(["Payment"])); });
    scheduleConn.on("PaymentRefunded",      () => { dispatch(paymentsApi.util.invalidateTags(["Payment"])); });

    // DesignReviewed is sent for an approval and for a change request alike (ReviewDesignCommand).
    designConn.on("DesignUploaded",        () => { dispatch(designsApi.util.invalidateTags(["Design"])); });
    designConn.on("DesignReviewed",        () => { dispatch(designsApi.util.invalidateTags(["Design"])); });
    designConn.on("DesignRevisionExpired", () => { dispatch(designsApi.util.invalidateTags(["Design"])); });

    // The bell's badge reads GET /notifications/unread-count; a push only says "ask again". The
    // payload is never read (an artist's or a client's connection gets the row's id and time only).
    notifConn.on("NotificationReceived", () => {
      dispatch(notificationsApi.util.invalidateTags(["NotificationLog", "NotificationUnreadCount"]));
      // A scheduled manual reminder fires this event when its job finishes (sent or failed) —
      // refresh the reminder dialog's history so a row doesn't stay "Scheduled" after it ran.
      dispatch(remindersApi.util.invalidateTags(["ManualReminder"]));
    });

    const outage = trackOutage(setLongOutage);

    // What each hub's events refresh, for the catch-up after a reconnect: the same tags as the
    // handlers above, the bell's unread count included.
    const scheduleHub = startStudioHub(scheduleConn, studioId, () => {
      dispatch(appointmentsApi.util.invalidateTags(["Appointment"]));
      dispatch(paymentsApi.util.invalidateTags(["Payment"]));
    }, (up) => { outage.status("schedule", up); });

    const designHub = startStudioHub(designConn, studioId, () => {
      dispatch(designsApi.util.invalidateTags(["Design"]));
    }, (up) => { outage.status("design", up); });

    const notifHub = startStudioHub(notifConn, studioId, () => {
      dispatch(notificationsApi.util.invalidateTags(["NotificationLog", "NotificationUnreadCount"]));
      dispatch(remindersApi.util.invalidateTags(["ManualReminder"]));
    }, (up) => { outage.status("notification", up); });

    return () => {
      outage.dispose();
      void scheduleHub.stop();
      void designHub.stop();
      void notifHub.stop();
    };
  }, [studioId, identity, accessToken, dispatch]);

  return { reconnecting: longOutage && !!studioId && !!identity };
}
