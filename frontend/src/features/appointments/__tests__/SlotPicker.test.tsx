import { describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { SlotPicker, type SlotListQuery } from "../components/SlotPicker";
import type { AvailableSlotsResponse } from "../appointment.types";

const zone = { status: "ready", timeZone: "Europe/Paris" } as const;
const today = { year: 2027, month: 6, day: 7 };

function emptyWeek(nextAvailable: string | null): AvailableSlotsResponse {
  const days = Array.from({ length: 7 }, (_, i) => ({ date: `2027-06-${String(7 + i).padStart(2, "0")}`, starts: [] as string[] }));
  return { from: "2027-06-07", to: "2027-06-13", durationMinutes: 60, stepMinutes: 60, days, nextAvailable };
}

const query = (data: AvailableSlotsResponse | undefined, extra: Partial<SlotListQuery> = {}): SlotListQuery =>
  ({ data, isFetching: false, isError: false, refetch: vi.fn(), ...extra });

describe("SlotPicker (C03)", () => {
  it("with nothing open this week it offers the next open time, and choosing it moves to that week", async () => {
    const onRangeStart = vi.fn();
    const user = userEvent.setup();
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={onRangeStart}
        query={query(emptyWeek("2027-06-17T12:00:00.000Z"))} selectedIso={null} onPick={vi.fn()} />,
    );

    expect(screen.getByText("No open times on these dates.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /next open time: thu 17 jun, 14:00/i }));

    expect(onRangeStart).toHaveBeenCalledWith({ year: 2027, month: 6, day: 14 });
  });

  it("with nothing open in the next 60 days it says so and points to typing a time", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={query(emptyWeek(null))} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByText(/no open times in the next 60 days\. you can still type a time below/i)).toBeInTheDocument();
  });

  it("can't go back before today", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={query(emptyWeek(null))} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByRole("button", { name: /earlier dates/i })).toBeDisabled();
    expect(screen.getByRole("button", { name: /later dates/i })).toBeEnabled();
  });

  it("shows a reason instead of a list when it can't be asked yet", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={null} waitingFor="Choose an artist first." selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByText("Choose an artist first.")).toBeInTheDocument();
  });
});

describe("SlotPicker: the 50-day card-deposit limit (2 Dec 2026)", () => {
  // Limit on Wed 9 Jun 2027 at 12:00 Paris (10:00 UTC): this week holds it, so the next week can't be shown.
  const latest = "2027-06-09T10:00:00.000Z";
  const limited = (nextAvailable: string | null): AvailableSlotsResponse => ({ ...emptyWeek(nextAvailable), latestStart: latest });

  it("says where a booking with a deposit stops, and won't go to later dates past it", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={query(limited("2027-06-08T08:00:00.000Z"))} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByText(/bookings with a deposit can start up to wed 9 jun, 12:00.*contact the studio/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /later dates/i })).toBeDisabled();
  });

  it("words a move of a card-paid booking as a move", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()} limitKind="move"
        query={query(limited("2027-06-08T08:00:00.000Z"))} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByText(/because its deposit was paid by card, this booking can move to a time up to wed 9 jun, 12:00/i)).toBeInTheDocument();
  });

  it("with nothing open before the limit it names the limit, not the 60 days, and doesn't invite typing a later time", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={query(limited(null))} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByText(/no open times up to wed 9 jun, 12:00, the latest this booking can take/i)).toBeInTheDocument();
    expect(screen.queryByText(/next 60 days/i)).not.toBeInTheDocument();
  });

  it("a limit further out leaves later dates open until the week that holds it", () => {
    render(
      <SlotPicker id="t" zone={zone} today={today} rangeStart={today} onRangeStart={vi.fn()}
        query={query({ ...emptyWeek(null), latestStart: "2027-06-20T10:00:00.000Z" })} selectedIso={null} onPick={vi.fn()} />,
    );
    expect(screen.getByRole("button", { name: /later dates/i })).toBeEnabled();
  });
});
