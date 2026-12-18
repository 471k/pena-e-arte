import { describe, it, expect } from "vitest";
import type { AppointmentResponse, AppointmentStatus } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import {
  appointmentSpan, buildLanes, daySummaryLine, minutesIntoDay, needleFraction, timelineHours, weekDays, weekUsesBars,
  NO_ARTIST_LANE,
} from "../dayTimeline";

// Wednesday 16 December 2026 in Tirana (UTC+1 in winter).
const TZ = "Europe/Tirane";
const DAY = { year: 2026, month: 12, day: 16 };
const at = (hhmm: string, date: string = "2026-12-16"): string => new Date(`${date}T${hhmm}:00+01:00`).toISOString();

function appt(id: string, from: string, to: string, over: Partial<AppointmentResponse> = {}): AppointmentResponse {
  return {
    id, studioId: "s", artistId: "a1", clientId: "c", date: at(from), endDate: at(to), durationMinutes: 60,
    status: "Confirmed" as AppointmentStatus, depositStatus: "Paid", depositAmount: 0, notes: null, createdAt: at("08:00"),
    ...over,
  };
}

function artist(id: string, firstName: string, lastName: string): ArtistResponse {
  return {
    id, studioId: "s", userId: null, firstName, lastName, email: `${id}@x.test`, specializations: [], hourlyRate: null,
    isActive: true, avatarUrl: null, portfolioImages: [], slug: null, createdAt: at("08:00"), updatedAt: at("08:00"),
  };
}

describe("minutesIntoDay: the studio's wall clock", () => {
  it("reads 14:20 in Tirana as minute 860, wherever the test runs", () => {
    expect(minutesIntoDay(new Date(at("14:20")), DAY, TZ)).toBe(860);
  });
  it("holds a time on another day to the day's edges", () => {
    expect(minutesIntoDay(new Date(at("23:00", "2026-12-15")), DAY, TZ)).toBe(0);
    expect(minutesIntoDay(new Date(at("01:00", "2026-12-17")), DAY, TZ)).toBe(1440);
  });
  it("keeps a session at its wall time on a clock-change day (29 March 2026, 02:00 → 03:00)", () => {
    const dst = { year: 2026, month: 3, day: 29 };
    expect(minutesIntoDay(new Date("2026-03-29T13:00:00Z"), dst, TZ)).toBe(15 * 60); // 15:00 CEST
  });
});

describe("timelineHours (D12)", () => {
  it("is 10:00 to 20:00 for a day inside those hours, and for an empty day", () => {
    expect(timelineHours([])).toEqual({ startHour: 10, endHour: 20 });
    expect(timelineHours([{ start: 11 * 60, end: 18 * 60 }])).toEqual({ startHour: 10, endHour: 20 });
  });
  it("starts at the first start's hour when that is earlier", () => {
    expect(timelineHours([{ start: 8 * 60 + 30, end: 10 * 60 }])).toEqual({ startHour: 8, endHour: 20 });
  });
  it("ends at the hour after the last end when that is later; an end on the hour is that hour", () => {
    expect(timelineHours([{ start: 19 * 60, end: 21 * 60 + 15 }])).toEqual({ startHour: 10, endHour: 22 });
    expect(timelineHours([{ start: 19 * 60, end: 21 * 60 }])).toEqual({ startHour: 10, endHour: 21 });
  });
  it("never runs past midnight", () => {
    expect(timelineHours([{ start: 22 * 60, end: 1440 }])).toEqual({ startHour: 10, endHour: 24 });
  });
});

describe("appointmentSpan", () => {
  it("gives a zero-length booking a 15-minute block, so it can be seen and opened", () => {
    expect(appointmentSpan(appt("x", "12:00", "12:00"), DAY, TZ)).toEqual({ start: 720, end: 735 });
  });
});

describe("buildLanes", () => {
  const artists = [artist("a1", "Ardit", "Hoxha"), artist("a2", "Elira", "Kola"), artist("a3", "Sara", "Meta")];

  it("has one lane per artist with a booking, in the artists list's order, and no lane for an artist with none", () => {
    const lanes = buildLanes([appt("1", "14:00", "15:00", { artistId: "a3" }), appt("2", "10:00", "11:00", { artistId: "a1" })], artists, DAY, TZ);
    expect(lanes.map((l) => l.name)).toEqual(["Ardit Hoxha", "Sara Meta"]);
  });

  it("puts bookings with no artist in a last 'No artist yet' lane", () => {
    const lanes = buildLanes([appt("1", "16:00", "18:00", { artistId: null }), appt("2", "10:00", "11:00")], artists, DAY, TZ);
    expect(lanes.map((l) => [l.name, l.unassigned])).toEqual([["Ardit Hoxha", false], [NO_ARTIST_LANE, true]]);
  });

  it("keeps a booking whose artist isn't in the list, in a lane named from the booking", () => {
    const lanes = buildLanes([appt("1", "16:00", "18:00", { artistId: "gone", artistName: "Ina Doko" })], artists, DAY, TZ);
    expect(lanes.map((l) => l.name)).toEqual(["Ina Doko"]);
  });

  it("orders a lane's bookings by start, and stacks overlapping ones in rows instead of covering each other", () => {
    const lanes = buildLanes([
      appt("late", "14:00", "16:00"),
      appt("early", "10:00", "12:00"),
      appt("rebooked", "14:30", "15:30", { status: "Cancelled" }),
      appt("after", "16:00", "17:00"),
    ], artists, DAY, TZ);
    const lane = lanes[0];
    expect(lane.items.map((i) => [i.appt.id, i.row])).toEqual([["early", 0], ["late", 0], ["rebooked", 1], ["after", 0]]);
    expect(lane.rows).toBe(2);
  });
});

describe("daySummaryLine", () => {
  const s = (statuses: AppointmentStatus[]) => daySummaryLine(statuses.map((st, i) => appt(String(i), "10:00", "11:00", { status: st })));
  it("counts every booking but cancelled and no-shows, and names the requests", () => {
    expect(s(["Confirmed", "Pending", "Pending", "Completed", "Cancelled", "NoShow"])).toBe("4 appointments today, 2 not confirmed yet");
  });
  it("is singular for one, leaves the clause out when nothing waits, and says so for none", () => {
    expect(s(["Confirmed"])).toBe("1 appointment today");
    expect(s(["Pending"])).toBe("1 appointment today, 1 not confirmed yet");
    expect(s([])).toBe("No appointments today");
    expect(s(["Cancelled", "NoShow"])).toBe("No appointments today");
  });
});

describe("needleFraction", () => {
  const hours = { startHour: 10, endHour: 20 };
  it("stands at now's place on the scale", () => {
    expect(needleFraction(new Date(at("15:00")), DAY, TZ, hours)).toBe(0.5);
    expect(needleFraction(new Date(at("10:00")), DAY, TZ, hours)).toBe(0);
    expect(needleFraction(new Date(at("20:00")), DAY, TZ, hours)).toBe(1);
  });
  it("is hidden (null) before the scale, after it, and on another day", () => {
    expect(needleFraction(new Date(at("09:59")), DAY, TZ, hours)).toBeNull();
    expect(needleFraction(new Date(at("20:01")), DAY, TZ, hours)).toBeNull();
    expect(needleFraction(new Date(at("15:00", "2026-12-17")), DAY, TZ, hours)).toBeNull();
  });
});

describe("weekDays and weekUsesBars", () => {
  it("counts the next seven studio days: booked and requested, not cancelled or no-show, nothing outside the week", () => {
    const days = weekDays([
      appt("1", "10:00", "11:00"),
      appt("2", "12:00", "13:00", { status: "Completed" }),
      appt("3", "14:00", "15:00", { status: "Pending" }),
      appt("4", "15:00", "16:00", { status: "Cancelled" }),
      appt("5", "16:00", "17:00", { status: "NoShow" }),
      { ...appt("6", "10:00", "11:00"), date: at("10:00", "2026-12-22") },
      { ...appt("7", "10:00", "11:00"), date: at("10:00", "2026-12-23") },
      // 00:30 in Tirana on the 17th is still the 16th in UTC: it counts on the 17th.
      { ...appt("8", "10:00", "11:00"), date: at("00:30", "2026-12-17") },
    ], DAY, TZ);
    expect(days.map((d) => [d.date.day, d.booked, d.requested])).toEqual([
      [16, 2, 1], [17, 1, 0], [18, 0, 0], [19, 0, 0], [20, 0, 0], [21, 0, 0], [22, 1, 0],
    ]);
  });
  it("switches the week to bars when a day has 13, not at 12", () => {
    const n = (count: number) => weekDays(Array.from({ length: count }, (_, i) => appt(String(i), "10:00", "11:00")), DAY, TZ);
    expect(weekUsesBars(n(12))).toBe(false);
    expect(weekUsesBars(n(13))).toBe(true);
  });
});
