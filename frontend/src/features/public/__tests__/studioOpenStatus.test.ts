import { describe, expect, it, vi, afterEach } from "vitest";
import { closureLines, studioOpenStatus, visitorOnAnotherClock } from "@/features/public/studioOpenStatus";
import type { PublicStudioHoursResponse } from "@/features/public/publicApi";

// Every case passes its own `now`, so no result depends on the day the tests run (#727: one passed only on Mondays).
// 22 December 2026 is a Tuesday; Tirana is UTC+1 in winter and UTC+2 in summer.
const TIRANE = "Europe/Tirane";
const at = (iso: string): Date => new Date(iso);
const TUESDAY_NOON = at("2026-12-22T11:00:00Z");

const open = (dayOfWeek: number, startTime = "09:00:00", endTime = "18:00:00"): PublicStudioHoursResponse =>
  ({ dayOfWeek, startTime, endTime, isOpen: true });
const MON_TO_FRI = [1, 2, 3, 4, 5].map((d) => open(d));

describe("studioOpenStatus", () => {
  const text = (now: Date, hours = MON_TO_FRI, closures: { startDate: string; endDate: string }[] = [], zone: string | null = TIRANE) =>
    studioOpenStatus(hours, closures, zone, now)?.text ?? null;

  it("is open between the two times, and says when it closes", () => {
    expect(studioOpenStatus(MON_TO_FRI, [], TIRANE, TUESDAY_NOON)).toEqual({ open: true, text: "Open now · closes 18:00" });
  });

  it("opens on the minute and closes on the minute", () => {
    expect(text(at("2026-12-22T07:59:59Z"))).toBe("Closed now · opens 09:00");
    expect(text(at("2026-12-22T08:00:00Z"))).toBe("Open now · closes 18:00");
    expect(text(at("2026-12-22T16:59:59Z"))).toBe("Open now · closes 18:00");
    expect(text(at("2026-12-22T17:00:00Z"))).toBe("Closed now · opens Wed 09:00");
  });

  it("over the weekend, names Monday", () => {
    expect(text(at("2026-12-18T20:00:00Z"))).toBe("Closed now · opens Mon 09:00"); // Friday evening
    expect(text(at("2026-12-20T11:00:00Z"))).toBe("Closed now · opens Mon 09:00"); // Sunday
  });

  it("a row marked closed is a closed day, whatever times it still carries", () => {
    const hours = [{ ...open(2), isOpen: false }, open(3)];
    expect(text(TUESDAY_NOON, hours)).toBe("Closed now · opens Wed 09:00");
  });

  it("inside a closure, says closed today and skips to the first open day after it", () => {
    expect(text(TUESDAY_NOON, MON_TO_FRI, [{ startDate: "2026-12-21", endDate: "2026-12-23" }])).toBe("Closed today · opens Thu 09:00");
  });

  it("a closure that ends before a weekend opens after the weekend, with the date once it's a week away or more", () => {
    const closures = [{ startDate: "2026-12-22", endDate: "2026-12-25" }];
    expect(text(TUESDAY_NOON, MON_TO_FRI, closures)).toBe("Closed today · opens Mon 09:00"); // six days ahead
    expect(text(TUESDAY_NOON, MON_TO_FRI, [{ startDate: "2026-12-22", endDate: "2027-01-02" }])).toBe("Closed today · opens Mon 4 Jan, 09:00");
  });

  it("a studio open one day a week names next week's day with its date, not a weekday that also means today", () => {
    expect(text(at("2026-12-22T20:00:00Z"), [open(2)])).toBe("Closed now · opens Tue 29 Dec, 09:00");
  });

  it("says nothing about opening when nothing opens in 14 days", () => {
    const closures = [{ startDate: "2026-12-20", endDate: "2027-01-31" }];
    expect(text(TUESDAY_NOON, MON_TO_FRI, closures)).toBe("Closed today");
    expect(text(at("2026-12-22T20:00:00Z"), MON_TO_FRI, [{ startDate: "2026-12-23", endDate: "2027-01-31" }])).toBe("Closed now");
  });

  it("without a usable time zone there is no status, rather than a guess in the visitor's own", () => {
    expect(text(TUESDAY_NOON, MON_TO_FRI, [], null)).toBeNull();
    expect(text(TUESDAY_NOON, MON_TO_FRI, [], "")).toBeNull();
    expect(text(TUESDAY_NOON, MON_TO_FRI, [], "Mars/Olympus")).toBeNull();
  });

  it("goes by the studio's clock and calendar: late Tuesday in UTC is already Wednesday morning in Tokyo", () => {
    expect(text(at("2026-12-22T23:30:00Z"), [open(3, "08:00:00")], [], "Asia/Tokyo")).toBe("Open now · closes 18:00");
    expect(text(at("2026-12-22T23:30:00Z"), [open(3, "08:00:00")], [], TIRANE)).toBe("Closed now · opens 08:00"); // 00:30 on Wednesday
  });

  // Tirana, 28 March 2027: 02:00 becomes 03:00. 25 October 2026: 03:00 becomes 02:00.
  it("holds on both days the clocks change", () => {
    const sunday = [open(0, "09:00:00", "14:00:00")];
    expect(text(at("2027-03-28T06:59:00Z"), sunday)).toBe("Closed now · opens 09:00"); // 08:59 summer time
    expect(text(at("2027-03-28T07:00:00Z"), sunday)).toBe("Open now · closes 14:00");
    expect(text(at("2026-10-25T07:59:00Z"), sunday)).toBe("Closed now · opens 09:00"); // 08:59 winter time
    expect(text(at("2026-10-25T08:00:00Z"), sunday)).toBe("Open now · closes 14:00");
  });
});

describe("closureLines", () => {
  const today = { year: 2026, month: 12, day: 22 };
  const line = (startDate: string, endDate: string): string[] => closureLines([{ startDate, endDate }], today);

  it("names one day, days in one month, and days across two", () => {
    expect(line("2026-12-24", "2026-12-24")).toEqual(["Closed 24 Dec"]);
    expect(line("2026-12-24", "2026-12-26")).toEqual(["Closed 24–26 Dec"]);
    expect(line("2026-12-30", "2027-01-02")).toEqual(["Closed 30 Dec – 2 Jan"]);
  });

  it("keeps one that is running, drops one that ended yesterday, and stops at 30 days ahead", () => {
    expect(line("2026-12-20", "2026-12-22")).toEqual(["Closed 20–22 Dec"]);
    expect(line("2026-12-20", "2026-12-21")).toEqual([]);
    expect(line("2027-01-21", "2027-01-22")).toEqual(["Closed 21–22 Jan"]);
    expect(line("2027-01-22", "2027-01-23")).toEqual([]);
  });
});

describe("visitorOnAnotherClock", () => {
  afterEach(() => vi.restoreAllMocks());

  // The visitor's clock is the browser's; the tests set what it reads instead of relying on the machine's zone.
  function visitorReads(day: number, hour: number, minute = 0): void {
    vi.spyOn(Date.prototype, "getDate").mockReturnValue(day);
    vi.spyOn(Date.prototype, "getHours").mockReturnValue(hour);
    vi.spyOn(Date.prototype, "getMinutes").mockReturnValue(minute);
  }

  it("is false for a visitor whose clock shows the studio's time, in whatever zone they are", () => {
    visitorReads(22, 12);
    expect(visitorOnAnotherClock(TUESDAY_NOON, TIRANE)).toBe(false);
  });

  it("is true for another hour, and for the same hour a day apart", () => {
    visitorReads(22, 11);
    expect(visitorOnAnotherClock(TUESDAY_NOON, TIRANE)).toBe(true);
    visitorReads(23, 12);
    expect(visitorOnAnotherClock(TUESDAY_NOON, TIRANE)).toBe(true);
  });

  it("says nothing when the studio's zone is unknown", () => {
    visitorReads(22, 3);
    expect(visitorOnAnotherClock(TUESDAY_NOON, null)).toBe(false);
  });
});
