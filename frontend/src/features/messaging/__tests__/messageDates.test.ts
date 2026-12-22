import { describe, it, expect } from "vitest";
import { dayHeading, dayKey, messageTime, rowDate } from "../messageDates";

// Built from local parts, so the test means the same in every time zone the suite runs in.
const NOW = new Date(2026, 11, 22, 15, 30);
const at = (y: number, m: number, d: number, h = 12, min = 0) => new Date(y, m - 1, d, h, min);

describe("messageDates", () => {
  it("names the day of a message", () => {
    expect(dayHeading(at(2026, 12, 22, 0, 1), NOW)).toBe("Today");
    expect(dayHeading(at(2026, 12, 21, 23, 59), NOW)).toBe("Yesterday");
    expect(dayHeading(at(2026, 12, 20), NOW)).toBe("Sunday 20 December");
    expect(dayHeading(at(2025, 12, 31), NOW)).toBe("Wednesday 31 December 2025");
  });

  it("finds yesterday across a month and a year", () => {
    expect(dayHeading(at(2026, 12, 31), at(2027, 1, 1, 0, 5))).toBe("Yesterday");
    expect(dayHeading(at(2027, 2, 28), at(2027, 3, 1))).toBe("Yesterday");
  });

  it("changes the day at midnight, not 24 hours later", () => {
    const message = at(2026, 12, 22, 23, 58);
    expect(dayHeading(message, at(2026, 12, 22, 23, 59))).toBe("Today");
    expect(dayHeading(message, at(2026, 12, 23, 0, 0))).toBe("Yesterday");
    expect(dayKey(message)).not.toBe(dayKey(at(2026, 12, 23, 0, 0)));
  });

  it("gives a row the time for today, a short date for this year, and the year for another", () => {
    expect(rowDate(at(2026, 12, 22, 9, 5).toISOString(), NOW)).toBe("09:05");
    expect(rowDate(at(2026, 12, 21, 9, 5).toISOString(), NOW)).toBe("21 Dec");
    expect(rowDate(at(2025, 12, 21, 9, 5).toISOString(), NOW)).toBe("21 Dec 2025");
    expect(messageTime(at(2026, 12, 22, 0, 0).toISOString())).toBe("00:00");
  });
});
