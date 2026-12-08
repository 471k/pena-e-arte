import { useEffect } from "react";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { createHubConnection } from "@/shared/signalr/createHubConnection";
import { hubBaseUrl } from "@/shared/signalr/hubBaseUrl";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { designsApi } from "@/features/designs/designsApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { incrementUnreadIfVisible } from "@/features/notifications/incrementUnreadIfVisible";
import type { NotificationPushSignal } from "@/features/notifications/notification.types";
import { isTokenExpired } from "@/shared/utils/jwt";

export function useSignalR(studioId: string | null | undefined) {
  const token    = useAppSelector((s) => s.auth.token);
  const dispatch = useAppDispatch();

  useEffect(() => {
    if (!studioId || !token || isTokenExpired(token)) return;

    // Direct to the local backend only for a dev browser on this machine; relative otherwise (see hubBaseUrl).
    const hubBase = hubBaseUrl();

    function buildConnection(path: string) {
      return createHubConnection(`${hubBase}${path}`, token!);
    }

    // The server decides what each connection hears from its role (StudioGroups.ResolveAudience):
    // an owner or artist gets every event with its payload; a client gets the event names only, and
    // for a notification its id and time. So the handlers below never read a payload beyond that:
    // they invalidate tags, and each role's own API reads return what that person may see.
    const scheduleConn = buildConnection("/hubs/schedule");
    const designConn   = buildConnection("/hubs/design");
    const notifConn    = buildConnection("/hubs/notification");

    // Every handler below must have a block body. A single-expression arrow function
    // (`() => dispatch(...)`) implicitly returns dispatch's return value, which SignalR's
    // client then tries to send back to the server as an invocation *result* — but these
    // are fire-and-forget server-to-client pushes the server never asked for a result on.
    // That mismatch doesn't just log a warning: it has been observed to disrupt processing
    // of the next message on the same connection, silently dropping it client-side.
    scheduleConn.on("AppointmentCreated",   () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); });
    scheduleConn.on("AppointmentConfirmed", () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); });
    scheduleConn.on("AppointmentCompleted", () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); });
    scheduleConn.on("AppointmentNoShow",    () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); });
    scheduleConn.on("AppointmentCancelled", () => { dispatch(appointmentsApi.util.invalidateTags(["Appointment"])); });
    scheduleConn.on("DepositCaptured",      () => {
      dispatch(paymentsApi.util.invalidateTags(["Payment"]));
      dispatch(appointmentsApi.util.invalidateTags(["Appointment"]));
    });
    scheduleConn.on("PaymentAuthorized",    () => { dispatch(paymentsApi.util.invalidateTags(["Payment"])); });
    scheduleConn.on("PaymentRefunded",      () => { dispatch(paymentsApi.util.invalidateTags(["Payment"])); });

    designConn.on("DesignUploaded",        () => { dispatch(designsApi.util.invalidateTags(["Design"])); });
    designConn.on("DesignReviewed",        () => { dispatch(designsApi.util.invalidateTags(["Design"])); });
    designConn.on("DesignRevisionExpired", () => { dispatch(designsApi.util.invalidateTags(["Design"])); });

    notifConn.on("NotificationReceived", (pushed?: NotificationPushSignal | null) => {
      dispatch(notificationsApi.util.invalidateTags(["NotificationLog"]));
      // A scheduled manual reminder fires this event when its job finishes (sent or failed) —
      // refresh the reminder dialog's history so a row doesn't stay "Scheduled" after it ran.
      dispatch(remindersApi.util.invalidateTags(["ManualReminder"]));
      void incrementUnreadIfVisible(dispatch, pushed);
    });

    const scheduleStart = scheduleConn
      .start()
      .then(() => scheduleConn.invoke("JoinStudio", studioId))
      .catch(() => {});

    const designStart = designConn
      .start()
      .then(() => designConn.invoke("JoinStudio", studioId))
      .catch(() => {});

    const notifStart = notifConn
      .start()
      .then(() => notifConn.invoke("JoinStudio", studioId))
      .catch(() => {});

    return () => {
      // Wait for the start handshake to settle before stopping — calling stop()
      // mid-negotiation makes SignalR log a spurious error on StrictMode remounts.
      void scheduleStart.finally(() => scheduleConn.stop());
      void designStart.finally(  () => designConn.stop());
      void notifStart.finally(   () => notifConn.stop());
    };
  }, [studioId, token, dispatch]);
}
