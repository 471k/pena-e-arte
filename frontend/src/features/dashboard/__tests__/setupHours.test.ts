import { describe, it, expect } from "vitest";
import { summariseHours } from "../setupHours";
import type { StudioHoursEntry } from "@/features/studios/studiosApi";

function week(open: Record<number, [string, string]>): StudioHoursEntry[] {
  return [0, 1, 2, 3, 4, 5, 6].map((d) => ({
    dayOfWeek: d, startTime: open[d]?.[0] ?? "09:00:00", endTime: open[d]?.[1] ?? "18:00:00", isOpen: d in open,
  }));
}

const NINE_TO_SIX: [string, string] = ["09:00:00", "18:00:00"];

describe("summariseHours (OWNER-DASHBOARD 2.4)", () => {
  it("says registration's default as one range, Monday first, with the weekend closed", () => {
    expect(summariseHours(week({ 1: NINE_TO_SIX, 2: NINE_TO_SIX, 3: NINE_TO_SIX, 4: NINE_TO_SIX, 5: NINE_TO_SIX })))
      .toEqual({ open: "Mon–Fri, 09:00–18:00", closed: "Weekends closed." });
  });

  it("splits a run where the times change, and names the closed days that aren't the weekend", () => {
    const s = summariseHours(week({ 1: NINE_TO_SIX, 2: NINE_TO_SIX, 3: ["10:00", "20:00"], 6: ["10:00", "14:00"] }));
    expect(s).toEqual({ open: "Mon–Tue, 09:00–18:00; Wed, 10:00–20:00; Sat, 10:00–14:00", closed: "Closed on Thu, Fri, Sun." });
  });

  it("doesn't join days across a closed day", () => {
    expect(summariseHours(week({ 1: NINE_TO_SIX, 3: NINE_TO_SIX }))!.open).toBe("Mon, 09:00–18:00; Wed, 09:00–18:00");
  });

  it("has no closed line when every day is open, and puts Sunday last", () => {
    const all = Object.fromEntries([0, 1, 2, 3, 4, 5, 6].map((d) => [d, NINE_TO_SIX])) as Record<number, [string, string]>;
    expect(summariseHours(week(all))).toEqual({ open: "Mon–Sun, 09:00–18:00", closed: null });
  });

  it("returns null with nothing to show, so the step keeps its general note", () => {
    expect(summariseHours(undefined)).toBeNull();
    expect(summariseHours([])).toBeNull();
    expect(summariseHours(week({}))).toBeNull();
  });
});
