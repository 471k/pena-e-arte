import { describe, it, expect } from "vitest";
import type { AppointmentResponse, AppointmentStatus } from "@/features/appointments/appointment.types";
import { splitAtNow } from "../todayOrder";

function s(id: string, start: string, end: string, status: AppointmentStatus = "Confirmed"): AppointmentResponse {
  return {
    id, studioId: "s", artistId: "a", clientId: "c", date: `2026-11-04T${start}:00Z`, endDate: `2026-11-04T${end}:00Z`,
    durationMinutes: 60, status, depositStatus: "Pending", depositAmount: 0, notes: null, createdAt: "2026-10-01T00:00:00Z",
  };
}
const at = (hhmm: string): Date => new Date(`2026-11-04T${hhmm}:00Z`);
const ids = (list: AppointmentResponse[]): string[] => list.map((a) => a.id);

describe("splitAtNow", () => {
  const day = [s("a", "08:00", "09:00", "Completed"), s("b", "10:00", "12:00"), s("c", "13:00", "14:00", "Pending"), s("d", "15:00", "16:00")];

  it("the session in progress is the main one; earlier before it, later after it", () => {
    const p = splitAtNow(day, at("11:00"));
    expect([ids(p.before), p.main?.id, p.inProgress, ids(p.after)]).toEqual([["a"], "b", true, ["c", "d"]]);
  });

  it("between sessions the next one is the main one, and it isn't in progress", () => {
    const p = splitAtNow(day, at("12:30"));
    expect([ids(p.before), p.main?.id, p.inProgress, ids(p.after)]).toEqual([["a", "b"], "c", false, ["d"]]);
  });

  it("a session starts being in progress at its start and stops at its end", () => {
    expect(splitAtNow(day, at("10:00")).inProgress).toBe(true);
    expect(splitAtNow(day, at("12:00")).main?.id).toBe("c");
  });

  it("a finished, cancelled or no-show session is never the main one, even if it is still to come", () => {
    const list = [s("x", "13:00", "14:00", "Cancelled"), s("y", "14:00", "15:00", "NoShow"), s("z", "16:00", "17:00", "Pending")];
    const p = splitAtNow(list, at("09:00"));
    expect([ids(p.before), p.main?.id, ids(p.after)]).toEqual([["x", "y"], "z", []]);
  });

  it("nothing in progress and nothing to come: no main session, the line after what has started", () => {
    const list = [s("a", "08:00", "09:00", "Completed"), s("b", "18:00", "19:00", "Cancelled")];
    const p = splitAtNow(list, at("12:00"));
    expect([ids(p.before), p.main, ids(p.after)]).toEqual([["a"], null, ["b"]]);
  });

  it("an empty day splits into nothing", () => {
    expect(splitAtNow([], at("12:00"))).toEqual({ before: [], main: null, inProgress: false, after: [] });
  });
});
