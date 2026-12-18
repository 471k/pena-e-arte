import { AppointmentStatus, type AppointmentResponse } from "@/features/appointments/appointment.types";

/**
 * The artist's day split at now (REDESIGN-INK P4): the sessions before, the main one (the session in progress, else
 * the next one still to come), and the sessions after. Pure; `sessions` arrive in time order and keep it.
 */

const UPCOMING = new Set<AppointmentStatus>([AppointmentStatus.Pending, AppointmentStatus.Confirmed]);

export interface TodayParts {
  before:     AppointmentResponse[];
  main:       AppointmentResponse | null;
  /** The main session has started (it is "in progress"), rather than being the next one. */
  inProgress: boolean;
  after:      AppointmentResponse[];
}

export function splitAtNow(sessions: AppointmentResponse[], now: Date): TodayParts {
  const t = now.getTime();
  const start = (a: AppointmentResponse): number => new Date(a.date).getTime();
  const end = (a: AppointmentResponse): number => new Date(a.endDate).getTime();
  const running = sessions.find((a) => UPCOMING.has(a.status) && start(a) <= t && t < end(a));
  const main = running ?? sessions.find((a) => UPCOMING.has(a.status) && start(a) > t) ?? null;
  if (main) {
    const i = sessions.indexOf(main);
    return { before: sessions.slice(0, i), main, inProgress: running !== undefined, after: sessions.slice(i + 1) };
  }
  // Nothing in progress and nothing to come: the now-line falls after everything that has started.
  return {
    before: sessions.filter((a) => start(a) <= t),
    main: null,
    inProgress: false,
    after: sessions.filter((a) => start(a) > t),
  };
}
