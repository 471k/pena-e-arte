import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor, fireEvent, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { delay, http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Toaster } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { artistsApi, type ArtistResponse } from "@/features/artists/artistsApi";
import { clientsApi, type ClientResponse } from "@/features/clients/clientsApi";
import { depositRulesApi } from "@/features/deposit-rules/depositRulesApi";
import type { DepositRuleResponse } from "@/features/deposit-rules/depositRule.types";
import { publicApi } from "@/features/public/publicApi";
import { servicesApi } from "@/features/services/servicesApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { StaffBookAppointmentPage } from "@/features/appointments/components/StaffBookAppointmentPage";
import { addWallDays, studioWallDate } from "@/shared/utils/studioDay";
import { wallDateKey } from "@/features/appointments/slotList";
import { Role } from "@/shared/types/roles";

const API = "http://localhost/api/v1";
const ZONE = "Europe/Tirane";
const LUNA_ID = "a1a1a1a1-0000-4000-8000-000000000001";
const MARCO_ID = "a1a1a1a1-0000-4000-8000-000000000002";
const BESA_ID = "c1c1c1c1-0000-4000-8000-000000000001";
const DRITA_ID = "c1c1c1c1-0000-4000-8000-000000000002";
const NEW_ID = "c1c1c1c1-0000-4000-8000-000000000003";

const LUNA: ArtistResponse = {
  id: LUNA_ID, studioId: "s-001", firstName: "Luna", lastName: "Artista", email: "luna@studio.test", specializations: [],
  hourlyRate: 80, portfolioImages: [], isActive: true, avatarUrl: null, slug: null, userId: "u-luna",
  createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z",
};
const MARCO: ArtistResponse = { ...LUNA, id: MARCO_ID, firstName: "Marco", email: "marco@studio.test", userId: null };
const GONE: ArtistResponse = { ...LUNA, id: "a1a1a1a1-0000-4000-8000-000000000003", firstName: "Gone", isActive: false };

const BESA: ClientResponse = {
  id: BESA_ID, studioId: "s-001", firstName: "Besa", lastName: "Klienti", email: "besa@test.example", phone: "+355690000001",
  createdAt: "2026-01-01T00:00:00Z", userId: null, artistId: null, artistName: null, erasureRequestedAt: null, archivedAt: null,
};
const DRITA: ClientResponse = {
  ...BESA, id: DRITA_ID, firstName: "Drita", lastName: "Newest", email: "drita@test.example", phone: null, createdAt: "2026-06-01T00:00:00Z",
};
const RULE: DepositRuleResponse = {
  id: "dr-001", studioId: "s-001", name: "Standard", amountFixed: 50, amountPercent: null, isActive: true,
  createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z", cancellationWindowHours: null, refundPercentOnLateCancel: 0,
};
const FLASH = {
  id: "5e5e5e5e-0000-4000-8000-000000000001", studioId: "s-001", name: "Small flash", description: null, durationMinutes: 90,
  depositAmount: 20, isActive: true, createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z",
};
const OPEN_WEEK = [0, 1, 2, 3, 4, 5, 6].map((dayOfWeek) => ({ dayOfWeek, startTime: "09:00:00", endTime: "18:00:00", isAvailable: true }));

/** Ten days from now, on the studio's clock. */
const DAY = wallDateKey(addWallDays(studioWallDate(new Date(), ZONE), 10));

let sent: Record<string, unknown>[] = [];
let slotRequests: URLSearchParams[] = [];

const server = setupServer(
  http.get(`${API}/studios/me`, () => HttpResponse.json({
    id: "s-001", name: "Test Studio", slug: "test-studio", city: "Tirana", timezone: ZONE, currency: "EUR", countryCode: "AL",
  })),
  http.get(`${API}/artists`, () => HttpResponse.json([LUNA, MARCO, GONE])),
  http.get(`${API}/artists/me`, () => HttpResponse.json(LUNA)),
  http.get(`${API}/artists/:id/schedule`, ({ params }) => HttpResponse.json({ artistId: params.id, schedule: OPEN_WEEK, blockedDates: [] })),
  http.get(`${API}/clients`, ({ request }) => {
    const search = (new URL(request.url).searchParams.get("search") ?? "").toLowerCase();
    return HttpResponse.json([BESA, DRITA].filter((c) => `${c.firstName} ${c.lastName} ${c.email} ${c.phone ?? ""}`.toLowerCase().includes(search)));
  }),
  http.get(`${API}/clients/:id`, ({ params }) => HttpResponse.json(params.id === DRITA_ID ? DRITA : BESA)),
  http.post(`${API}/clients`, async ({ request }) => {
    const body = (await request.json()) as Record<string, unknown>;
    return HttpResponse.json({ ...BESA, ...body, id: NEW_ID, createdAt: "2026-12-01T00:00:00Z" });
  }),
  http.get(`${API}/deposit-rules`, () => HttpResponse.json([RULE])),
  // The rate behind the deposit's second currency: none here.
  http.get(`${API}/public/*`, () => HttpResponse.json({}, { status: 404 })),
  http.get(`${API}/services`, () => HttpResponse.json([FLASH])),
  http.get(`${API}/appointments/booking-confirmation`, () => HttpResponse.json({ emailsClient: true })),
  http.get(`${API}/appointments/available-slots`, ({ request }) => {
    const params = new URL(request.url).searchParams;
    slotRequests.push(params);
    return HttpResponse.json({ from: params.get("from"), to: params.get("to"), durationMinutes: 60, stepMinutes: 60, days: [], nextAvailable: null });
  }),
  http.get(`${API}/appointments/check-slot`, () => HttpResponse.json({ available: true, reason: null })),
  http.post(`${API}/appointments`, async ({ request }) => {
    sent.push((await request.json()) as Record<string, unknown>);
    return HttpResponse.json({ id: "appt-new", status: "Confirmed" });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { sent = []; slotRequests = []; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function open(role: Role = Role.Owner, search = "") {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
      [artistsApi.reducerPath]: artistsApi.reducer,
      [clientsApi.reducerPath]: clientsApi.reducer,
      [depositRulesApi.reducerPath]: depositRulesApi.reducer,
      [publicApi.reducerPath]: publicApi.reducer,
      [servicesApi.reducerPath]: servicesApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(
      appointmentsApi.middleware, artistsApi.middleware, clientsApi.middleware, depositRulesApi.middleware, servicesApi.middleware,
      studiosApi.middleware, publicApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "o@test.example" }, token: "fake", tenantId: "t1", role } as any,
    },
  });
  // A data router, as in the app: the question before leaving needs one.
  const router = createMemoryRouter([
    { path: "/appointments/new", element: <StaffBookAppointmentPage /> },
    { path: "/appointments/:id", element: <p>The appointment&apos;s page</p> },
    { path: "/schedule", element: <p>The schedule</p> },
    { path: "/schedule/availability", element: <p>Availability</p> },
  ], { initialEntries: ["/schedule", `/appointments/new${search}`], initialIndex: 1 });
  const view = render(<Provider store={store}><Toaster /><RouterProvider router={router} /></Provider>);
  return { router, ...view };
}

const client = () => screen.findByRole("combobox", { name: /^client/i });
const book = () => screen.getByRole("button", { name: "Book appointment" });
const review = () => within(screen.getByTestId("staff-booking-review"));
const setTime = (value: string) => fireEvent.change(screen.getByLabelText(/^date and time/i), { target: { value } });

async function chooseClient(user: ReturnType<typeof userEvent.setup>, name: string) {
  await user.click(await client());
  await user.click(await screen.findByRole("option", { name: new RegExp(name) }));
}

async function chooseArtist(user: ReturnType<typeof userEvent.setup>, name: string) {
  await user.click(screen.getByRole("combobox", { name: /^artist/i }));
  await user.click(await screen.findByRole("option", { name }));
}

describe("an owner books for a client", () => {
  it("sends exactly what the server needs, then shows the appointment", async () => {
    const user = userEvent.setup();
    const { router } = open();
    await chooseClient(user, "Besa Klienti");
    await chooseArtist(user, "Marco Artista");
    setTime(`${DAY}T14:00`);
    await user.type(screen.getByLabelText(/what's it for/i), "  A swallow on the wrist ");
    await user.type(screen.getByLabelText(/^notes/i), "Called today");
    expect(await screen.findByTestId("who-is-told")).toHaveTextContent("Besa gets an email with the time.");
    await user.click(book());

    expect(await screen.findByText("The appointment's page")).toBeInTheDocument();
    expect(router.state.location.pathname).toBe("/appointments/appt-new");
    expect(await screen.findByText("Booked. Besa gets an email.")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    const { date, ...rest } = sent[0];
    expect(rest).toEqual({
      artistId: MARCO_ID, clientId: BESA_ID, durationMinutes: 60, serviceId: null, depositRuleId: null,
      notes: "Called today", tattooDescription: "A swallow on the wrist",
    });
    expect(new Intl.DateTimeFormat("en-GB", { timeZone: ZONE, dateStyle: "short", timeStyle: "short" }).format(new Date(String(date))))
      .toBe(`${DAY.slice(8)}/${DAY.slice(5, 7)}/${DAY.slice(0, 4)}, 14:00`);
  });

  it("with a service: its length, its deposit and its name, and no description needed", async () => {
    const user = userEvent.setup();
    open();
    await chooseClient(user, "Besa Klienti");
    await chooseArtist(user, "Luna Artista");
    await user.click(await screen.findByRole("combobox", { name: /service/i }));
    await user.click(await screen.findByRole("option", { name: /Small flash/ }));
    expect(screen.queryByRole("combobox", { name: /session length/i })).not.toBeInTheDocument();
    setTime(`${DAY}T10:00`);
    await waitFor(() => expect(review().getByText("Deposit").nextElementSibling).toHaveTextContent(/€\s?20/));
    expect(review().getByText("Deposit").nextElementSibling).toHaveTextContent("Booking charges nothing.");
    await user.click(book());

    await screen.findByText("The appointment's page");
    expect(sent[0]).toMatchObject({ serviceId: FLASH.id, durationMinutes: 90, tattooDescription: "Small flash", notes: null });
  });

  it("offers active artists only, and doesn't ask for one where there is just one", async () => {
    const user = userEvent.setup();
    const { unmount } = open();
    await client();
    await user.click(screen.getByRole("combobox", { name: /^artist/i }));
    expect((await screen.findAllByRole("option")).map((o) => o.textContent)).toEqual(["Luna Artista", "Marco Artista"]);
    unmount();

    server.use(http.get(`${API}/artists`, () => HttpResponse.json([LUNA, GONE])));
    open();
    await client();
    expect(screen.queryByRole("combobox", { name: /^artist/i })).not.toBeInTheDocument();
    expect(review().getByText("Luna Artista")).toBeInTheDocument();
  });

  it("names every missing field, takes the focus there, and sends nothing", async () => {
    const user = userEvent.setup();
    open();
    await client();
    await user.click(book());

    const summary = await screen.findByRole("alert", { name: "There are 4 things to fix" });
    expect(summary).toHaveFocus();
    expect(summary).toHaveTextContent(/Choose a client from the list/);
    expect(screen.getAllByText("Select an artist").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Select date and time").length).toBeGreaterThan(0);
    expect(screen.getAllByText("Say in a few words what it's for").length).toBeGreaterThan(0);
    expect(sent).toHaveLength(0);
  });

  it("refuses a time less than 30 minutes ahead before asking the server", async () => {
    const user = userEvent.setup();
    open(Role.Owner, `?client=${BESA_ID}&artist=${LUNA_ID}`);
    await waitFor(async () => expect(await client()).toHaveValue("Besa Klienti"));
    const soon = new Date(Date.now() + 10 * 60_000);
    const parts = new Intl.DateTimeFormat("sv-SE", { timeZone: ZONE, dateStyle: "short", timeStyle: "short" }).format(soon);
    setTime(parts.replace(" ", "T"));
    await user.type(screen.getByLabelText(/what's it for/i), "Line work");
    await user.click(book());

    expect((await screen.findAllByText("Choose a time at least 30 minutes from now")).length).toBeGreaterThan(0);
    expect(sent).toHaveLength(0);
  });

  it("says so when the studio's confirmation emails are off, and promises none", async () => {
    server.use(http.get(`${API}/appointments/booking-confirmation`, () => HttpResponse.json({ emailsClient: false })));
    const user = userEvent.setup();
    open(Role.Owner, `?client=${BESA_ID}&artist=${LUNA_ID}`);
    expect(await screen.findByTestId("who-is-told")).toHaveTextContent("switched off, so Besa gets none. Tell them the time yourself.");
    setTime(`${DAY}T14:00`);
    await user.type(screen.getByLabelText(/what's it for/i), "Line work");
    await user.click(book());
    expect(await screen.findByText("Booked.")).toBeInTheDocument();
    expect(screen.queryByText(/gets an email/)).not.toBeInTheDocument();
  });
});

describe("an artist books", () => {
  it("only with themselves: no choice of artist, and their own id is sent", async () => {
    const user = userEvent.setup();
    open(Role.Artist, `?artist=${MARCO_ID}`);
    await chooseClient(user, "Drita Newest");
    expect(screen.getByText("With you")).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: /^artist/i })).not.toBeInTheDocument();
    setTime(`${DAY}T11:00`);
    await user.type(screen.getByLabelText(/what's it for/i), "Touch-up");
    await user.click(book());
    await screen.findByText("The appointment's page");
    expect(sent[0]).toMatchObject({ artistId: LUNA_ID, clientId: DRITA_ID });
  });

  it("without working hours: says so, with the way to set them", async () => {
    server.use(http.get(`${API}/artists/:id/schedule`, ({ params }) =>
      HttpResponse.json({ artistId: params.id, schedule: OPEN_WEEK.map((d) => ({ ...d, isAvailable: false })), blockedDates: [] })));
    open(Role.Artist);
    const notice = await screen.findByTestId("no-hours");
    expect(notice).toHaveTextContent("You have no working hours yet");
    expect(within(notice).getByRole("link", { name: "Set your hours" })).toHaveAttribute("href", "/schedule/availability");
  });
});

describe("what the way in already knows", () => {
  it("client, artist and day are chosen, and the open times start on that day", async () => {
    open(Role.Owner, `?client=${DRITA_ID}&artist=${MARCO_ID}&date=${DAY}`);
    await waitFor(async () => expect(await client()).toHaveValue("Drita Newest"));
    expect(review().getByText("Marco Artista")).toBeInTheDocument();
    await waitFor(() => expect(slotRequests.at(-1)?.get("from")).toBe(DAY));
    expect(slotRequests.at(-1)?.get("artistId")).toBe(MARCO_ID);
  });

  it("a day that is over starts today", async () => {
    open(Role.Owner, `?artist=${MARCO_ID}&date=2020-01-06`);
    await waitFor(() => expect(slotRequests.at(-1)?.get("from")).toBe(wallDateKey(studioWallDate(new Date(), ZONE))));
  });

  it.each([
    ["archived", { ...BESA, archivedAt: "2026-02-01T00:00:00Z" }, /is archived/],
    ["being erased", { ...BESA, erasureRequestedAt: "2026-02-01T00:00:00Z" }, /data is being deleted/],
  ])("a client who is %s isn't chosen, and the page says why", async (_state, body, words) => {
    server.use(http.get(`${API}/clients/:id`, () => HttpResponse.json(body)));
    open(Role.Owner, `?client=${BESA_ID}`);
    expect(await screen.findByText(words)).toBeInTheDocument();
    expect(await client()).toHaveValue("");
  });

  it("a client who arrives after the button was pressed takes the complaint with them", async () => {
    let arrive: () => void = () => {};
    const arrived = new Promise<void>((resolve) => { arrive = resolve; });
    server.use(http.get(`${API}/clients/:id`, async () => { await arrived; return HttpResponse.json(BESA); }));
    const user = userEvent.setup();
    open(Role.Owner, `?client=${BESA_ID}&artist=${LUNA_ID}`);
    await client();
    await user.click(book());
    expect((await screen.findAllByText(/Choose a client from the list/)).length).toBeGreaterThan(0);
    arrive();
    await waitFor(async () => expect(await client()).toHaveValue("Besa Klienti"));
    expect(screen.queryByText(/Choose a client from the list/)).not.toBeInTheDocument();
  });

  it("a client who can't be loaded can still be chosen from the list", async () => {
    server.use(http.get(`${API}/clients/:id`, () => HttpResponse.json({ message: "no" }, { status: 404 })));
    const user = userEvent.setup();
    open(Role.Owner, `?client=${BESA_ID}`);
    expect(await screen.findByText("This client couldn't be loaded. Choose them below.")).toBeInTheDocument();
    await chooseClient(user, "Drita Newest");
    expect(screen.queryByText(/couldn't be loaded. Choose them below/)).not.toBeInTheDocument();
  });
});

describe("a new client in between", () => {
  it("is chosen after saving, and nothing else in the form is lost", async () => {
    const user = userEvent.setup();
    open(Role.Owner, `?artist=${LUNA_ID}`);
    await client();
    setTime(`${DAY}T14:00`);
    await user.type(screen.getByLabelText(/what's it for/i), "A swallow");
    await user.click(screen.getByRole("button", { name: "New client" }));

    const dialog = await screen.findByRole("dialog", { name: "New client" });
    await user.type(within(dialog).getByLabelText("First name"), "Era");
    await user.type(within(dialog).getByLabelText("Last name"), "Nova");
    await user.type(within(dialog).getByLabelText("Email"), "era@test.example");
    await user.click(within(dialog).getByRole("button", { name: "Create Client" }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(await client()).toHaveValue("Era Nova");
    expect(screen.getByLabelText(/what's it for/i)).toHaveValue("A swallow");
    expect(screen.getByLabelText(/^date and time/i)).toHaveValue(`${DAY}T14:00`);
    // Saving the client must not have sent the form behind the dialog.
    expect(sent).toHaveLength(0);
    expect(screen.queryByText("Select date and time")).not.toBeInTheDocument();
    await user.click(book());
    await screen.findByText("The appointment's page");
    expect(sent[0]).toMatchObject({ clientId: NEW_ID, artistId: LUNA_ID });
  });

  it("shows the server's reason when the email is taken", async () => {
    server.use(http.post(`${API}/clients`, () => HttpResponse.json({ message: "A client with this email already exists." }, { status: 409 })));
    const user = userEvent.setup();
    open(Role.Owner, `?artist=${LUNA_ID}`);
    await client();
    await user.click(screen.getByRole("button", { name: "New client" }));
    const dialog = await screen.findByRole("dialog", { name: "New client" });
    await user.type(within(dialog).getByLabelText("First name"), "Era");
    await user.type(within(dialog).getByLabelText("Last name"), "Nova");
    await user.type(within(dialog).getByLabelText("Email"), "era@test.example");
    await user.click(within(dialog).getByRole("button", { name: "Create Client" }));
    expect(await within(dialog).findByRole("alert")).toHaveTextContent("A client with this email already exists.");
  });
});

describe("the client list", () => {
  it("newest first, without archived clients, and works from the keyboard alone", async () => {
    server.use(http.get(`${API}/clients`, () => HttpResponse.json([BESA, DRITA, { ...BESA, id: "x", firstName: "Old", archivedAt: "2026-01-01T00:00:00Z" }])));
    const user = userEvent.setup();
    open();
    await user.click(await client());
    expect((await screen.findAllByRole("option")).map((o) => o.firstElementChild?.textContent)).toEqual(["Drita Newest", "Besa Klienti"]);
    const shown: string[] = [];
    const scroll = vi.spyOn(HTMLElement.prototype, "scrollIntoView").mockImplementation(function (this: HTMLElement) { shown.push(this.textContent ?? ""); });
    await user.keyboard("{ArrowDown}{ArrowDown}");
    expect(shown).toEqual([expect.stringContaining("Drita Newest"), expect.stringContaining("Besa Klienti")]);
    scroll.mockRestore();
    await user.keyboard("{Enter}");
    expect(await client()).toHaveValue("Besa Klienti");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  it("changing the name takes the choice back", async () => {
    const user = userEvent.setup();
    open(Role.Owner, `?client=${BESA_ID}`);
    await waitFor(async () => expect(await client()).toHaveValue("Besa Klienti"));
    await user.type(await client(), "x");
    expect(review().getAllByText("Not chosen yet").length).toBeGreaterThan(1);
  });

  it("nobody yet, nobody found, and a list that can't load", async () => {
    server.use(http.get(`${API}/clients`, () => HttpResponse.json([])));
    const user = userEvent.setup();
    const { unmount } = open();
    expect(await screen.findByText(/You have no clients yet/)).toBeInTheDocument();
    await user.type(await client(), "zz");
    expect(await screen.findByText(/Nobody found for "zz"/)).toBeInTheDocument();
    unmount();

    server.use(http.get(`${API}/clients`, () => HttpResponse.json({}, { status: 500 })));
    open();
    expect(await screen.findByText(/Couldn't load your clients/)).toBeInTheDocument();
    server.use(http.get(`${API}/clients`, () => HttpResponse.json([BESA])));
    await user.click(screen.getByRole("button", { name: "Try again" }));
    await user.click(await client());
    expect(await screen.findByRole("option", { name: /Besa/ })).toBeInTheDocument();
  });
});

describe("when the booking doesn't go through", () => {
  async function fill(user: ReturnType<typeof userEvent.setup>) {
    open(Role.Owner, `?client=${BESA_ID}&artist=${LUNA_ID}`);
    await waitFor(async () => expect(await client()).toHaveValue("Besa Klienti"));
    setTime(`${DAY}T14:00`);
    await user.type(screen.getByLabelText(/what's it for/i), "Line work");
  }

  it("the time was just taken: everything stays, and the open times are asked for again", async () => {
    server.use(http.post(`${API}/appointments`, () =>
      HttpResponse.json({ message: "taken", code: "SLOT_ALREADY_BOOKED" }, { status: 409 })));
    const user = userEvent.setup();
    await fill(user);
    await waitFor(() => expect(slotRequests.length).toBeGreaterThan(0));
    const before = slotRequests.length;
    expect(await screen.findByText("This slot is available")).toBeInTheDocument();
    await user.click(book());
    expect((await screen.findAllByText("That time was just booked. Choose another time.")).length).toBeGreaterThan(0);
    expect(screen.queryByText("This slot is available")).not.toBeInTheDocument();
    expect(await screen.findByRole("alert", { name: "There's 1 thing to fix" })).toHaveFocus();
    await waitFor(() => expect(slotRequests.length).toBeGreaterThan(before));
    expect(screen.getByLabelText(/what's it for/i)).toHaveValue("Line work");
    expect(await client()).toHaveValue("Besa Klienti");
  });

  it("the server's reason is shown as it is", async () => {
    server.use(http.post(`${API}/appointments`, () =>
      HttpResponse.json({ message: "Your plan includes 30 bookings a month." }, { status: 422 })));
    const user = userEvent.setup();
    await fill(user);
    await user.click(book());
    expect(await screen.findByText("Your plan includes 30 bookings a month.")).toBeInTheDocument();

    // Correcting something afterwards: a new error must not pull the focus out of the field.
    const what = screen.getByLabelText(/what's it for/i);
    await user.clear(what);
    expect((await screen.findAllByText("Say in a few words what it's for")).length).toBeGreaterThan(0);
    expect(what).toHaveFocus();
  });

  it("without a connection: a second try is safe", async () => {
    server.use(http.post(`${API}/appointments`, () => HttpResponse.error()));
    const user = userEvent.setup();
    await fill(user);
    await user.click(book());
    expect(await screen.findByText(/Couldn't reach TattooOS/)).toHaveTextContent("the same time can't be booked twice");
    expect(book()).toBeEnabled();
  });

  it("a double click books once", async () => {
    server.use(http.post(`${API}/appointments`, async ({ request }) => {
      sent.push((await request.json()) as Record<string, unknown>);
      await delay(80);
      return HttpResponse.json({ id: "appt-new", status: "Confirmed" });
    }));
    const user = userEvent.setup();
    await fill(user);
    await user.dblClick(book());
    await screen.findByText("The appointment's page");
    expect(sent).toHaveLength(1);
  });
});

describe("the page around it", () => {
  it("artists that can't load: a reason and Try again", async () => {
    server.use(http.get(`${API}/artists`, () => HttpResponse.json({}, { status: 500 })));
    const user = userEvent.setup();
    open();
    expect(await screen.findByText(/Couldn't load the studio's artists/)).toBeInTheDocument();
    server.use(http.get(`${API}/artists`, () => HttpResponse.json([LUNA])));
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await client()).toBeInTheDocument();
  });

  it("no active artist: the way to add one, and no form", async () => {
    server.use(http.get(`${API}/artists`, () => HttpResponse.json([GONE])));
    open();
    expect(await screen.findByText("No artist to book yet")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Open Artists" })).toHaveAttribute("href", "/artists");
    expect(screen.queryByRole("button", { name: "Book appointment" })).not.toBeInTheDocument();
  });

  it("nothing open for 60 days: staff read what to check, not that they can ask", async () => {
    open(Role.Owner, `?artist=${LUNA_ID}`);
    expect(await screen.findByText(/No open times in the next 60 days\. Check this artist's working hours/)).toBeInTheDocument();
    expect(screen.queryByText(/to ask/)).not.toBeInTheDocument();
  });

  it("the same page for somebody else starts anew, so it asks first", async () => {
    const user = userEvent.setup();
    const { router } = open(Role.Owner, `?client=${BESA_ID}`);
    await user.type(await screen.findByLabelText(/what's it for/i), "Line work");
    void router.navigate("/appointments/new");
    expect(await screen.findByRole("alertdialog", { name: "Leave this page?" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Stay on this page" }));
    expect(screen.getByLabelText(/what's it for/i)).toHaveValue("Line work");
    expect(router.state.location.search).toBe(`?client=${BESA_ID}`);
  });

  it("asks before leaving once something is entered, and not before or after booking", async () => {
    const user = userEvent.setup();
    const { router, unmount } = open();
    await client();
    await user.click(screen.getByRole("button", { name: "Back" }));
    expect(await screen.findByText("The schedule")).toBeInTheDocument();
    unmount();

    const again = open();
    await chooseClient(user, "Besa Klienti");
    await user.click(screen.getByRole("button", { name: "Back" }));
    expect(await screen.findByRole("alertdialog", { name: "Leave this page?" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Stay on this page" }));
    expect(await client()).toHaveValue("Besa Klienti");
    expect(router.state.location.pathname).toBe("/schedule");
    expect(again.router.state.location.pathname).toBe("/appointments/new");
  });
});
