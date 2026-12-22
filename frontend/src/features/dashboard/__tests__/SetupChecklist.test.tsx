import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import {
  studiosApi,
  type SetupAreaKey,
  type SetupAreaState,
  type SetupReadinessResponse,
  type StudioHoursEntry,
} from "@/features/studios/studiosApi";
import { SetupChecklist } from "@/features/dashboard/components/SetupChecklist";

// The QR step saves a file through the shared helper; the test checks it was asked to, not jsdom's anchor download.
const saveQrCode = vi.fn();
vi.mock("@/features/studios/qrCodeDownload", () => ({
  saveQrCode: (...args: unknown[]) => saveQrCode(...args),
  qrCodeFileName: (slug: string, format: string) => `${slug}-qr.${format}`,
}));

const toastSuccess = vi.fn();
const toastError = vi.fn();
vi.mock("sonner", () => ({ toast: { success: (m: string) => toastSuccess(m), error: (m: string) => toastError(m) } }));

// E05a (O02) + OWNER-DASHBOARD 2.4: the checklist reads GET /studios/me/setup-readiness, each area NotConfigured /
// DefaultUnreviewed / Reviewed. Areas are listed here in the server's order, which is not the order shown.
type Areas = Partial<Record<SetupAreaKey, SetupAreaState>>;
function readiness(areas: Areas): SetupReadinessResponse {
  return {
    areas: (Object.keys(areas) as SetupAreaKey[]).map((area) => ({
      area, state: areas[area]!, reviewedAt: areas[area] === "Reviewed" ? "2026-12-21T09:00:00Z" : null,
    })),
  };
}

const ALL_OPEN: Areas = {
  Artists: "NotConfigured", Services: "NotConfigured", BookingPage: "NotConfigured",
  DepositRules: "NotConfigured", Hours: "DefaultUnreviewed", PayModel: "DefaultUnreviewed",
};

/** What the server sends since STUDIO-PAGE (22 Dec 2026): the four steps that make the public page ready. */
const ALL_TEN_OPEN: Areas = {
  ...ALL_OPEN,
  PortfolioPhotos: "NotConfigured", CoverPhoto: "NotConfigured", Description: "NotConfigured", Logo: "NotConfigured",
};

const SEEDED_HOURS: StudioHoursEntry[] = [0, 1, 2, 3, 4, 5, 6].map((d) => ({
  dayOfWeek: d, startTime: "09:00", endTime: "18:00", isOpen: d >= 1 && d <= 5,
}) as StudioHoursEntry);

let readinessResponse: SetupReadinessResponse = readiness(ALL_OPEN);
let readinessStatus = 200;
let hoursStatus = 200;
let confirmCalls = 0;
let sharedCalls = 0;

function markReviewed(area: SetupAreaKey) {
  readinessResponse = {
    areas: readinessResponse.areas.map((a) => (a.area === area ? { ...a, state: "Reviewed" } : a)),
  };
}

const server = setupServer(
  http.get("http://localhost/api/v1/studios/me/setup-readiness", () =>
    readinessStatus === 200
      ? HttpResponse.json(readinessResponse)
      : HttpResponse.json({ title: "boom" }, { status: readinessStatus }),
  ),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "stud-0001", slug: "ink-house", name: "Ink House", timezone: "Europe/Tirane", currency: "EUR" })),
  http.get("http://localhost/api/v1/studios/stud-0001/hours", () =>
    hoursStatus === 200 ? HttpResponse.json(SEEDED_HOURS) : HttpResponse.json({}, { status: hoursStatus })),
  http.get("http://localhost/api/v1/studios/stud-0001/qr", () =>
    new HttpResponse(new Blob(["png"], { type: "image/png" }), { headers: { "Content-Type": "image/png" } })),
  http.post("http://localhost/api/v1/studios/me/hours/confirm", () => {
    confirmCalls += 1;
    markReviewed("Hours");
    return new HttpResponse(null, { status: 204 });
  }),
  http.post("http://localhost/api/v1/studios/me/booking-page-shared", () => {
    sharedCalls += 1;
    markReviewed("BookingPage");
    return new HttpResponse(null, { status: 204 });
  }),
);

beforeAll(() => {
  server.listen({ onUnhandledRequest: "error" });
  // jsdom has no object URLs; the studios API turns the QR blob into one.
  if (!URL.createObjectURL) Object.defineProperty(URL, "createObjectURL", { value: () => "blob:qr", configurable: true });
});
afterEach(() => {
  server.resetHandlers();
  cleanup();
  localStorage.clear();
  vi.restoreAllMocks();
  saveQrCode.mockReset();
  toastSuccess.mockReset();
  toastError.mockReset();
  readinessResponse = readiness(ALL_OPEN);
  readinessStatus = 200;
  hoursStatus = 200;
  confirmCalls = 0;
  sharedCalls = 0;
});
afterAll(() => server.close());

function renderChecklist() {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@ink.test" }, token: "fake-token", tenantId: "stud-0001", role: "owner", pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/dashboard"]}>
        <Routes>
          <Route path="/dashboard" element={<SetupChecklist />} />
          <Route path="/artists" element={<div data-testid="artists-page" />} />
          <Route path="/artists/new" element={<div data-testid="new-artist-page" />} />
          <Route path="/deposit-rules/new" element={<div data-testid="new-deposit-rule-page" />} />
          <Route path="/studios/me" element={<div data-testid="studio-settings-page" />} />
          <Route path="/services" element={<div data-testid="services-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

function openStepKeys(): string[] {
  return screen.getAllByRole("listitem")
    .map((li) => li.getAttribute("data-testid"))
    .filter((id): id is string => id !== null && id.startsWith("setup-area-"))
    .map((id) => id.replace("setup-area-", ""));
}

describe("SetupChecklist", () => {
  it("lists open steps in the order a new studio needs them, numbered, whatever order the server sends", async () => {
    renderChecklist();
    expect(await screen.findByRole("heading", { level: 2, name: "Finish setting up" })).toBeInTheDocument();
    expect(openStepKeys()).toEqual(["Services", "BookingPage", "Hours", "PayModel", "Artists", "DepositRules"]);
  });

  it("puts the four public-page steps between the services and sharing the page, and counts ten", async () => {
    readinessResponse = readiness({ ...ALL_TEN_OPEN, Artists: "Reviewed" });
    renderChecklist();
    expect(await screen.findByTestId("setup-progress-text")).toHaveTextContent(/^1 of 10 done\./);
    expect(openStepKeys()).toEqual([
      "Services", "PortfolioPhotos", "CoverPhoto", "Description", "Logo", "BookingPage", "Hours", "PayModel", "DepositRules",
    ]);
  });

  // An API from before the four steps (the frontend can roll out first) sends six areas: six are shown and counted.
  it("still counts six when the server sends no public-page steps", async () => {
    renderChecklist();
    expect(await screen.findByTestId("setup-progress-text")).toHaveTextContent(/^0 of 6 done\./);
    expect(screen.queryByTestId("setup-area-Logo")).not.toBeInTheDocument();
  });

  it.each([
    ["PortfolioPhotos", "Add at least 6 photos of your work", "Clients choose an artist by their work; your artists’ photos show on your page.", "Add photos", "artists-page"],
    ["CoverPhoto", "Add a cover photo", "The first thing clients see on your page.", "Add photo", "studio-settings-page"],
    ["Description", "Write a short description", "Your style, walk-ins and languages, in a few lines.", "Write it", "studio-settings-page"],
    ["Logo", "Add your logo", "Shown next to your studio’s name.", "Add logo", "studio-settings-page"],
  ])("the %s step says why and goes where it is done", async (area, title, note, cta, landsOn) => {
    const user = userEvent.setup();
    readinessResponse = readiness(ALL_TEN_OPEN);
    renderChecklist();
    const step = await screen.findByTestId(`setup-area-${area}`);
    expect(within(step).getByRole("heading", { name: title })).toBeInTheDocument();
    expect(step).toHaveTextContent(note);
    await user.click(within(step).getByRole("button", { name: cta }));
    expect(screen.getByTestId(landsOn)).toBeInTheDocument();
  });

  it("says how many are done, and that clients can book once services are in", async () => {
    readinessResponse = readiness({ ...ALL_OPEN, Artists: "Reviewed" });
    renderChecklist();
    const text = await screen.findByTestId("setup-progress-text");
    expect(text).toHaveTextContent("1 of 6 done. Clients can book once your services are in.");
    const bar = screen.getByRole("progressbar", { name: "Setup progress" });
    expect(bar).toHaveAttribute("aria-valuenow", "1");
    expect(bar).toHaveAttribute("aria-valuemax", "6");
  });

  it("leaves the services sentence out once services are done", async () => {
    readinessResponse = readiness({ ...ALL_OPEN, Services: "Reviewed" });
    renderChecklist();
    expect(await screen.findByTestId("setup-progress-text")).toHaveTextContent(/^1 of 6 done\.$/);
  });

  it("badges a step 'To do' when nothing is set and 'Review' when it was set for the owner", async () => {
    renderChecklist();
    await screen.findByTestId("setup-checklist");
    expect(within(screen.getByTestId("setup-area-Services")).getByTestId("setup-badge")).toHaveTextContent("To do");
    expect(within(screen.getByTestId("setup-area-Hours")).getByTestId("setup-badge")).toHaveTextContent("Review");
    expect(within(screen.getByTestId("setup-area-PayModel")).getByTestId("setup-badge")).toHaveTextContent("Review");
  });

  it("folds finished steps into one line, without strike-through", async () => {
    readinessResponse = readiness({ ...ALL_OPEN, Artists: "Reviewed", DepositRules: "Reviewed" });
    renderChecklist();
    const done = await screen.findByTestId("setup-done");
    expect(done.tagName).toBe("DETAILS");
    expect(within(done).getByText("2 done: Add your first artist, Set a deposit rule")).toBeInTheDocument();
    expect(screen.queryByTestId("setup-area-Artists")).not.toBeInTheDocument();
    expect(document.querySelector(".line-through")).toBeNull();
  });

  it("Hide for now hides it for this studio, and Show setup brings it back", async () => {
    const user = userEvent.setup();
    renderChecklist();
    await user.click(await screen.findByRole("button", { name: "Hide for now" }));
    expect(screen.queryByRole("heading", { name: "Finish setting up" })).not.toBeInTheDocument();
    expect(localStorage.getItem("tattooos.setupHidden.stud-0001")).toBe("1");
    await user.click(screen.getByRole("button", { name: "Show setup (6 left)" }));
    expect(screen.getByRole("heading", { name: "Finish setting up" })).toBeInTheDocument();
    expect(localStorage.getItem("tattooos.setupHidden.stud-0001")).toBeNull();
  });

  it("stays hidden on the next visit", async () => {
    localStorage.setItem("tattooos.setupHidden.stud-0001", "1");
    renderChecklist();
    expect(await screen.findByRole("button", { name: "Show setup (6 left)" })).toBeInTheDocument();
  });

  it("when storage refuses, it stays shown rather than hiding for this visit only", async () => {
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new Error("quota"); });
    const user = userEvent.setup();
    renderChecklist();
    await user.click(await screen.findByRole("button", { name: "Hide for now" }));
    expect(screen.getByRole("heading", { name: "Finish setting up" })).toBeInTheDocument();
  });

  it("shows the hours it set for the owner, and Keep these hours confirms them", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-Hours");
    expect(await within(step).findByTestId("setup-hours-note"))
      .toHaveTextContent("We set these for you: Mon–Fri, 09:00–18:00. Weekends closed.");
    await user.click(within(step).getByRole("button", { name: "Keep these hours" }));
    await waitFor(() => expect(confirmCalls).toBe(1));
    expect(toastSuccess).toHaveBeenCalledWith("Opening hours confirmed");
    await waitFor(() => expect(screen.queryByTestId("setup-area-Hours")).not.toBeInTheDocument());
  });

  it("falls back to the general note when the hours can't be read", async () => {
    hoursStatus = 500;
    renderChecklist();
    const step = await screen.findByTestId("setup-area-Hours");
    expect(await within(step).findByText("We've set opening hours for you. Check they're right.")).toBeInTheDocument();
    expect(within(step).queryByTestId("setup-hours-note")).not.toBeInTheDocument();
  });

  it("Change hours goes to the hours in Studio Settings", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-Hours");
    await user.click(within(step).getByRole("button", { name: "Change hours" }));
    expect(screen.getByTestId("studio-settings-page")).toBeInTheDocument();
  });

  it("the pay model step says why it matters and goes to the form", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-PayModel");
    expect(step).toHaveTextContent("Artists can't see their earnings until you set their rate.");
    await user.click(within(step).getByRole("button", { name: "Set pay model" }));
    expect(screen.getByTestId("studio-settings-page")).toBeInTheDocument();
  });

  it("the booking page step shows the address, read-only and labelled", async () => {
    renderChecklist();
    const step = await screen.findByTestId("setup-area-BookingPage");
    expect(step).toHaveTextContent("Put this link in your Instagram bio and messages so clients can book you.");
    const field = await within(step).findByRole("textbox", { name: "Your booking page's address" });
    expect(field).toHaveAttribute("readonly");
    expect((field as HTMLInputElement).value).toMatch(/\/s\/ink-house$/);
  });

  it("Copy link copies the address, says so, and marks the step done", async () => {
    const user = userEvent.setup();
    const writeText = vi.fn().mockResolvedValue(undefined);
    renderChecklist();
    const step = await screen.findByTestId("setup-area-BookingPage");
    Object.defineProperty(navigator, "clipboard", { value: { writeText }, configurable: true });
    await user.click(await within(step).findByRole("button", { name: "Copy link" }));
    await waitFor(() => expect(sharedCalls).toBe(1));
    expect(writeText).toHaveBeenCalledWith(expect.stringMatching(/\/s\/ink-house$/));
    expect(toastSuccess).toHaveBeenCalledWith("Link copied");
    await waitFor(() => expect(screen.queryByTestId("setup-area-BookingPage")).not.toBeInTheDocument());
  });

  it("when the clipboard refuses, it selects the address and says how to copy, without marking", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-BookingPage");
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText: vi.fn().mockRejectedValue(new Error("denied")) }, configurable: true,
    });
    await user.click(await within(step).findByRole("button", { name: "Copy link" }));
    expect(await within(step).findByText("Press Ctrl C to copy.")).toBeInTheDocument();
    expect(document.activeElement).toBe(within(step).getByRole("textbox"));
    expect(sharedCalls).toBe(0);
  });

  it("QR code downloads the code and marks the step done", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-BookingPage");
    await user.click(await within(step).findByRole("button", { name: "QR code" }));
    await waitFor(() => expect(sharedCalls).toBe(1));
    expect(saveQrCode).toHaveBeenCalledWith(expect.any(String), "ink-house", "png");
  });

  it("Done marks the step without copying", async () => {
    const user = userEvent.setup();
    renderChecklist();
    const step = await screen.findByTestId("setup-area-BookingPage");
    await user.click(await within(step).findByRole("button", { name: "Done" }));
    await waitFor(() => expect(sharedCalls).toBe(1));
  });

  it("the other steps' buttons go to their pages", async () => {
    const user = userEvent.setup();
    renderChecklist();
    await user.click(within(await screen.findByTestId("setup-area-Artists")).getByRole("button", { name: "Add artist" }));
    expect(screen.getByTestId("new-artist-page")).toBeInTheDocument();
  });

  it("ignores an area it doesn't know: no crash, and it doesn't count toward the total", async () => {
    readinessResponse = {
      areas: [
        ...readiness({ Services: "NotConfigured" }).areas,
        { area: "SomethingNew" as SetupAreaKey, state: "NotConfigured", reviewedAt: null },
      ],
    };
    renderChecklist();
    expect(await screen.findByTestId("setup-progress-text")).toHaveTextContent(/^0 of 1 done\./);
    expect(openStepKeys()).toEqual(["Services"]);
  });

  it("is gone once every step is done", async () => {
    readinessResponse = readiness({
      Artists: "Reviewed", Services: "Reviewed", BookingPage: "Reviewed",
      DepositRules: "Reviewed", Hours: "Reviewed", PayModel: "Reviewed",
    });
    renderChecklist();
    await waitFor(() => expect(screen.queryByTestId("setup-checklist")).not.toBeInTheDocument());
    expect(screen.queryByTestId("setup-checklist-hidden")).not.toBeInTheDocument();
  });

  it("never claims setup is complete when the read fails: it says so with a 40px Try again", async () => {
    readinessStatus = 500;
    renderChecklist();
    expect(await screen.findByRole("alert")).toHaveTextContent("We couldn't check your studio setup just now.");
    expect(screen.getByRole("button", { name: /try again/i })).toHaveClass("min-h-10");
  });
});
