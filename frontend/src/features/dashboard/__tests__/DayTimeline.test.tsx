import { describe, it, expect, afterEach, vi } from "vitest";
import { render, screen, within, cleanup, act, renderHook } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import type { AppointmentResponse, AppointmentStatus } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import { DayTimeline } from "../components/DayTimeline";
import { ThisWeek } from "../components/ThisWeek";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";

afterEach(() => { cleanup(); vi.useRealTimers(); });

const TZ = "Europe/Tirane";
const DAY = { year: 2026, month: 12, day: 16 };
const at = (hhmm: string, date: string = "2026-12-16"): string => new Date(`${date}T${hhmm}:00+01:00`).toISOString();

function appt(id: string, from: string, to: string, over: Partial<AppointmentResponse> = {}): AppointmentResponse {
  return {
    id, studioId: "s", artistId: "a1", clientId: "c", date: at(from), endDate: at(to), durationMinutes: 60,
    status: "Confirmed" as AppointmentStatus, depositStatus: "Paid", depositAmount: 0, notes: null, createdAt: at("08:00"),
    clientName: `Client ${id}`, ...over,
  };
}

const ARTISTS: ArtistResponse[] = [{
  id: "a1", studioId: "s", userId: null, firstName: "Ardit", lastName: "Hoxha", email: "a@x.test", specializations: [],
  hourlyRate: null, isActive: true, avatarUrl: null, portfolioImages: [], slug: null, createdAt: at("08:00"), updatedAt: at("08:00"),
}];

function renderDay(appointments: AppointmentResponse[], now: string = at("14:20")) {
  render(
    <MemoryRouter>
      <DayTimeline appointments={appointments} artists={ARTISTS} day={DAY} timeZone={TZ} now={new Date(now)} />
    </MemoryRouter>,
  );
  return { timeline: screen.getByTestId("day-timeline"), list: screen.getByTestId("day-list") };
}

describe("DayTimeline: the five status shapes (D13)", () => {
  const cases: [AppointmentStatus, string, string[]][] = [
    ["Pending",   "Requested", ["border-2", "border-dashed", "border-link"]],
    ["Confirmed", "Confirmed", ["bg-foreground", "text-background"]],
    ["Completed", "Completed", ["status-dotwork", "border-border"]],
    ["Cancelled", "Cancelled", ["border-dashed", "border-border", "text-muted-foreground"]],
    ["NoShow",    "No show",   ["border-2", "border-warning-text"]],
  ];
  it.each(cases)("%s: named '<client>, <service>, %s' and drawn with its shape", (status, word, classes) => {
    const { timeline } = renderDay([appt("1", "10:00", "12:00", { status, serviceName: "Fineline rose" })], at("09:00"));
    const link = within(timeline).getByRole("link", { name: `Client 1, Fineline rose, ${word}` });
    for (const c of classes) expect(link).toHaveClass(c);
    expect(link).toHaveAttribute("href", "/appointments/1");
    // The word is on the block, not only in its name.
    expect(link).toHaveTextContent(word);
  });

  it("strikes a cancelled booking's name through, and marks a no-show with its circle-slash", () => {
    const { timeline } = renderDay([
      appt("c", "10:00", "11:00", { status: "Cancelled" }),
      appt("n", "12:00", "13:00", { status: "NoShow" }),
    ], at("09:00"));
    expect(within(timeline).getByText("Client c")).toHaveClass("line-through");
    expect(within(timeline).getByRole("link", { name: /Client n, No show/ }).querySelector("svg")).not.toBeNull();
  });

  it("names the booking by the brief when it has no service, and by the client alone when it has neither", () => {
    const { timeline } = renderDay([
      appt("b", "10:00", "11:00", { tattooDescription: "Small swallow on the wrist" }),
      appt("x", "12:00", "13:00"),
    ], at("09:00"));
    expect(within(timeline).getByRole("link", { name: "Client b, Small swallow on the wrist, Confirmed" })).toBeInTheDocument();
    expect(within(timeline).getByRole("link", { name: "Client x, Confirmed" })).toBeInTheDocument();
  });

  it("describes each block with its time span", () => {
    const { timeline } = renderDay([appt("1", "10:30", "13:30")], at("09:00"));
    expect(within(timeline).getByRole("link", { name: /Client 1/ })).toHaveAccessibleDescription("10:30 to 13:30");
  });
});

describe("DayTimeline: positions and the hour scale", () => {
  it("places a block by its start and length on the 10:00 to 20:00 scale", () => {
    const { timeline } = renderDay([appt("1", "12:00", "15:00")]);
    const block = within(timeline).getByTestId("timeline-block");
    expect(block.style.left).toBe("20%");
    expect(block.style.width).toBe("30%");
  });

  it("widens the scale per D12 and labels every 2 hours from its start", () => {
    const { timeline } = renderDay([appt("1", "08:30", "09:30"), appt("2", "20:00", "21:30")]);
    expect(within(timeline).getByText("08:00")).toBeInTheDocument();
    expect(within(timeline).getByText("22:00")).toBeInTheDocument();
    expect(within(timeline).queryByText("09:00")).not.toBeInTheDocument();
    const first = within(timeline).getAllByTestId("timeline-block")[0];
    expect(parseFloat(first.style.left)).toBeCloseTo((30 / (14 * 60)) * 100, 3);
  });

  it("stacks two overlapping bookings of one artist in two rows", () => {
    const { timeline } = renderDay([appt("1", "14:00", "16:00"), appt("2", "14:30", "15:30", { status: "Cancelled" })]);
    const [a, b] = within(timeline).getAllByTestId("timeline-block");
    expect(a.style.top).not.toBe(b.style.top);
  });

  it("names an unassigned request's lane 'No artist yet', in the link colour", () => {
    const { timeline } = renderDay([appt("1", "16:00", "18:00", { artistId: null, status: "Pending" })]);
    expect(within(timeline).getByRole("heading", { level: 3, name: "No artist yet" })).toHaveClass("text-link");
  });
});

describe("DayTimeline: the needle", () => {
  it("stands at now, with the time beside it", () => {
    const { timeline } = renderDay([appt("1", "10:00", "12:00")], at("15:00"));
    const needle = within(timeline).getByTestId("timeline-needle");
    // calc(8rem + (100% - 8rem) * 0.5), which the browser (and jsdom) simplify to half the width plus 4rem.
    expect(needle.style.left).toBe("calc(50% + 4rem)");
    expect(needle).toHaveTextContent("Now 15:00");
    expect(needle.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
  });

  it("is hidden when now is outside the day's scale", () => {
    const { timeline, list } = renderDay([appt("1", "10:00", "12:00")], at("21:30"));
    expect(within(timeline).queryByTestId("timeline-needle")).not.toBeInTheDocument();
    expect(within(list).queryByTestId("day-list-now")).not.toBeInTheDocument();
  });

  it("draws the time gone by of a started confirmed session as a dotwork strip, and none on one not started", () => {
    const { timeline } = renderDay([appt("1", "14:00", "18:00"), appt("2", "16:00", "17:00", { artistId: null })], at("15:00"));
    const blocks = within(timeline).getAllByTestId("timeline-block");
    const strip = within(blocks[0]).getByTestId("progress-strip");
    expect(strip.style.width).toBe("25%");
    expect(strip).toHaveClass("status-dotwork");
    expect(within(blocks[1]).queryByTestId("progress-strip")).not.toBeInTheDocument();
  });
});

describe("DayTimeline: the list below 800px", () => {
  it("is hidden from 800px (page-md) and the timeline below it, each in the other's place", () => {
    const { timeline, list } = renderDay([appt("1", "10:00", "12:00")]);
    expect(timeline.parentElement).toHaveClass("hidden", "page-md:block");
    expect(list.parentElement).toHaveClass("page-md:hidden");
  });

  it("starts with the time now, then each artist under an h3 with their bookings as rows, and 'In progress' on the one happening now", () => {
    const { list } = renderDay([appt("done", "10:30", "13:30", { status: "Completed" }), appt("now", "14:00", "18:00")]);
    expect(within(list).getByTestId("day-list-now")).toHaveTextContent("Now 14:20");
    expect(within(list).getByRole("heading", { level: 3, name: "Ardit Hoxha" })).toBeInTheDocument();
    const rows = within(list).getAllByRole("listitem");
    expect(rows[0]).toHaveTextContent(/^10:30 to 13:30/);
    expect(within(rows[1]).getByRole("link", { name: "Client now, Confirmed, In progress" })).toBeInTheDocument();
    expect(within(rows[0]).queryByTestId("in-progress")).not.toBeInTheDocument();
  });

  it("has a key naming the five shapes", () => {
    renderDay([appt("1", "10:00", "12:00")]);
    const key = screen.getByRole("list", { name: "What the shapes mean" });
    expect(within(key).getAllByRole("listitem").map((li) => li.textContent)).toEqual(
      ["Requested", "Confirmed", "Completed", "Cancelled", "No show"]);
  });
});

describe("ThisWeek", () => {
  function renderWeek(appointments: AppointmentResponse[]) {
    render(
      <ThisWeek appointments={appointments} today={DAY} timeZone={TZ} isLoading={false} isError={false}
        depositsDue={2} depositWindowDays={7} depositsLoading={false} />,
    );
    return screen.getByTestId("this-week");
  }

  it("draws dots up to 12 on a day", () => {
    const week = renderWeek(Array.from({ length: 12 }, (_, i) => appt(String(i), "10:00", "11:00")));
    expect(within(week).getAllByTestId("week-dot")).toHaveLength(12);
    expect(within(week).queryByTestId("week-bar")).not.toBeInTheDocument();
    expect(within(week).getByTestId("week-total")).toHaveTextContent("12 appointments. One dot each.");
  });

  it("switches the whole week to bars with the number when a day has 13", () => {
    const week = renderWeek([
      ...Array.from({ length: 13 }, (_, i) => appt(String(i), "10:00", "11:00")),
      { ...appt("tomorrow", "10:00", "11:00"), date: at("10:00", "2026-12-17") },
    ]);
    expect(within(week).queryByTestId("week-dot")).not.toBeInTheDocument();
    expect(within(week).getAllByTestId("week-bar")).toHaveLength(2);
    expect(within(week).getByTestId("week-total")).toHaveTextContent(/^14 appointments\.$/);
    expect(within(week).getAllByTestId("week-day")[0]).toHaveTextContent("13");
    expect(within(week).getByText("Busy week: more than 12 on one day, so it's shown as bars.")).toBeInTheDocument();
  });

  it("says each day in words for a screen reader and underlines today", () => {
    const week = renderWeek([appt("1", "10:00", "11:00"), appt("2", "12:00", "13:00", { status: "Pending" })]);
    const [today, tomorrow] = within(week).getAllByTestId("week-day");
    expect(today).toHaveTextContent("Wednesday 16 December: 2 appointments, 1 waiting");
    expect(today).toHaveAttribute("data-today", "true");
    expect(tomorrow).toHaveTextContent("Thursday 17 December: 0 appointments, 0 waiting");
    expect(tomorrow).toHaveAttribute("data-today", "false");
  });

  it("shows the unpaid deposits number under the week", () => {
    const week = renderWeek([]);
    expect(within(week).getByTestId("stat-deposits")).toHaveTextContent(/^Unpaid deposits, next 7 days2$/);
  });
});

describe("useMinuteClock", () => {
  it("moves on the minute, once a minute, and stops when unmounted", () => {
    vi.useFakeTimers();
    vi.setSystemTime(new Date("2026-12-16T13:20:30Z"));
    const { result, unmount } = renderHook(() => useMinuteClock());
    expect(result.current.toISOString()).toBe("2026-12-16T13:20:30.000Z");
    act(() => { vi.advanceTimersByTime(29_000); });
    expect(result.current.getUTCMinutes()).toBe(20);
    act(() => { vi.advanceTimersByTime(1_100); });
    expect(result.current.getUTCMinutes()).toBe(21);
    act(() => { vi.advanceTimersByTime(60_000); });
    expect(result.current.getUTCMinutes()).toBe(22);
    unmount();
    expect(vi.getTimerCount()).toBe(0);
  });
});
