import { vi, describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Toaster } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { clientsApi } from "@/features/clients/clientsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { intakeFormsApi } from "@/features/forms/intakeFormsApi";
import { consentFormsApi } from "@/features/forms/consentFormsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { studiosApi } from "@/features/studios/studiosApi";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import type {
  ClientNote,
  ClientResponse,
  ClientProfileResponse,
  TattooRecordResponse,
  PortableClientProfile,
} from "@/features/clients/clientsApi";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import type { IntakeFormResponse, ConsentFormResponse } from "@/features/forms/form.types";
import { AppointmentStatus, DepositStatus } from "@/features/appointments/appointment.types";
import { ClientDetailPage } from "@/features/clients/components/ClientDetailPage";
import { Role } from "@/shared/types/roles";
import { billingApi } from "@/features/billing/billingApi";
import { withViewerZone } from "@/test/viewerZone";

// D05 phase 4b: whether an admin's support session is active, switched per test. The module's real constant (the
// reason sentence) is kept; only the one-line hook is replaced.
let supportSession = false;
vi.mock("@/shared/hooks/useSupportView", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/shared/hooks/useSupportView")>()),
  useSupportView: () => supportSession,
}));


// S01 rule B: a record timestamp (when something happened) reads in the VIEWER's own zone, so the expected text is
// computed with the same Intl call the component makes. A better fixture time can't replace this: the nightly sweep
// runs from UTC-11 to UTC+14, a 25-hour span, and no instant keeps one calendar date across all of it.
const viewerDay = (iso: string): string =>
  new Date(iso).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });

// ── Seed data ──────────────────────────────────────────────────────────────────

const CLIENT_ID = "client-001";

const CLIENT: ClientResponse = {
  id:         CLIENT_ID,
  studioId:   "stud-0001",
  firstName:  "Ana",
  lastName:   "Ferreira",
  email:      "ana.ferreira@ink-soul.test",
  phone:      "+351 912 111 222",
  createdAt:  "2024-01-10T09:00:00.000Z",
  userId:     "u-ana",
  artistId:   "artist-001",
  artistName: "Marta Reis",
  erasureRequestedAt: null, archivedAt: null,
};

const PROFILE: ClientProfileResponse = {
  id:               "profile-001",
  clientId:         CLIENT_ID,
  studioId:         "stud-0001",
  dateOfBirth:      "1990-05-15",
  medicalNotes:     "None",
  allergies:        "Latex",
  bodyMapLocations: ["chest"],
  updatedAt:        "2026-01-01T00:00:00.000Z",
  allowCrossTenantRead: false,
};

const ARTIST: ArtistResponse = {
  id:              "artist-001",
  studioId:        "stud-0001",
  firstName:       "Marta",
  lastName:        "Reis",
  email:           "marta@ink-soul.test",
  specializations: [],
  hourlyRate:      null,
  isActive:        true,
  avatarUrl:       null,
  portfolioImages: [],
  slug: null,
  userId:          null,
  createdAt:       "2024-01-01T00:00:00.000Z",
  updatedAt:       "2024-01-01T00:00:00.000Z",
};

const TATTOO: TattooRecordResponse = {
  id:            "tattoo-001",
  clientId:      CLIENT_ID,
  artistId:      ARTIST.id,
  appointmentId: null,
  description:   "Rose on forearm",
  bodyLocation:  "left_forearm",
  photoUrls:     [],
  photoDisplayUrls: [],
  completedAt:   "2025-03-01T00:00:00.000Z",
  createdAt:     "2025-03-01T00:00:00.000Z",
};

const APPOINTMENT: AppointmentResponse = {
  id:              "appt-001",
  studioId:        "stud-0001",
  artistId:        ARTIST.id,
  clientId:        CLIENT_ID,
  date:            "2026-07-01T10:00:00.000Z",
  endDate:         "2026-07-01T12:00:00.000Z",
  durationMinutes: 120,
  status:          AppointmentStatus.Confirmed,
  depositStatus:   DepositStatus.Paid,
  depositAmount:   50,
  notes:           null,
  createdAt:       "2026-06-01T00:00:00.000Z",
};

const INTAKE_FORM: IntakeFormResponse = {
  id:            "intake-001",
  studioId:      "stud-0001",
  clientId:      CLIENT_ID,
  appointmentId: null,
  formData:      "{}",
  fileUrl:       null,
  submittedAt:   "2026-01-05T00:00:00.000Z",
  createdAt:     "2026-01-05T00:00:00.000Z",
};

const CONSENT_FORM: ConsentFormResponse = {
  id:            "consent-001",
  studioId:      "stud-0001",
  clientId:      CLIENT_ID,
  clientName:    "Test Client",
  appointmentId: "appt-001",
  fileUrl:       null,
  signatureData: "sig",
  signedAt:      "2026-01-06T00:00:00.000Z",
  createdAt:     "2026-01-06T00:00:00.000Z",
};

const PORTABLE_PROFILE: PortableClientProfile = {
  displayName:   "Ana F.",
  tattooHistory: [
    {
      bodyLocation:    "Chest",
      photoUrls:       [],
      description:     "Skull from another studio",
      completedAt:     "2024-11-01T00:00:00.000Z",
      artistFirstName: "Joana",
    },
  ],
};

const NOTE: ClientNote = {
  id: "note-001", authorName: "Olta Demo", body: "Prefers mornings.", createdAt: "2026-01-06T09:00:00.000Z", editedAt: null,
  canEdit: false, canDelete: true,
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // The reminder dialog preselects the studio's country in its phone field.
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "s-001", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL" }),
  ),
  http.get("http://localhost/api/v1/clients/:id", () => HttpResponse.json(CLIENT)),
  http.get("http://localhost/api/v1/clients/:id/profile", () => HttpResponse.json(PROFILE)),
  http.put("http://localhost/api/v1/clients/:id/profile", async ({ request }) => {
    const body = (await request.json()) as Record<string, unknown>;
    return HttpResponse.json({ ...PROFILE, ...body });
  }),
  http.patch("http://localhost/api/v1/clients/:id/profile/body-map", async ({ request }) => {
    const body = (await request.json()) as { locations: string[] };
    return HttpResponse.json({ ...PROFILE, bodyMapLocations: body.locations });
  }),
  http.get("http://localhost/api/v1/clients/:id/tattoos", () => HttpResponse.json([TATTOO])),
  http.get("http://localhost/api/v1/clients/:id/notes", () => HttpResponse.json([NOTE])),
  http.get("http://localhost/api/v1/artists", () => HttpResponse.json([ARTIST])),
  http.patch("http://localhost/api/v1/clients/:id/artist", async ({ request }) => {
    const body = (await request.json()) as { artistId: string | null };
    return HttpResponse.json({
      ...CLIENT,
      artistId:   body.artistId,
      artistName: body.artistId ? ARTIST.firstName + " " + ARTIST.lastName : null,
    });
  }),
  http.get("http://localhost/api/v1/clients/:userId/portable-profile", () => HttpResponse.json(null)),
  http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([APPOINTMENT])),
  http.get("http://localhost/api/v1/intake-forms", () => HttpResponse.json([INTAKE_FORM])),
  http.get("http://localhost/api/v1/consent-forms", () => HttpResponse.json([CONSENT_FORM])),
  http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([])),
  http.post("http://localhost/api/v1/clients/:id/erase-data", () =>
    new HttpResponse(null, { status: 204 })),
  http.post("http://localhost/api/v1/clients/:id/archive", () =>
    new HttpResponse(null, { status: 204 })),
  http.post("http://localhost/api/v1/clients/:id/restore", () =>
    new HttpResponse(null, { status: 204 })),
  http.post("http://localhost/api/v1/clients/:id/cancel-erasure", () =>
    new HttpResponse(null, { status: 204 })),
  // SubscriptionGatedButton reads the subscription and the studio (D05 phase 4b): an active owner by default.
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(role: Role) {
  return configureStore({
    reducer: {
      [billingApi.reducerPath]: billingApi.reducer,
      auth: authReducer,
      [clientsApi.reducerPath]: clientsApi.reducer,
      [artistsApi.reducerPath]: artistsApi.reducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
      [intakeFormsApi.reducerPath]: intakeFormsApi.reducer,
      [consentFormsApi.reducerPath]: consentFormsApi.reducer,
      [remindersApi.reducerPath]: remindersApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) =>
      gd().concat(billingApi.middleware, 
        clientsApi.middleware,
        artistsApi.middleware,
        appointmentsApi.middleware,
        intakeFormsApi.middleware,
        consentFormsApi.middleware,
        remindersApi.middleware,
        studiosApi.middleware,
      ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "test@ink-soul.test" }, token: "fake", tenantId: "t1", role } as any,
    },
  });
}

function BookingAddress() {
  const { pathname, search } = useLocation();
  return <output data-testid="booking-address">{pathname + search}</output>;
}

function renderPage(role: Role = Role.Owner) {
  render(
    <Provider store={makeStore(role)}>
      <Toaster />
      <MemoryRouter initialEntries={[`/clients/${CLIENT_ID}`]}>
        <Routes>
          <Route path="/clients/:id" element={<ClientDetailPage />} />
          <Route path="/clients" element={<div data-testid="list-page" />} />
          <Route path="/appointments/new" element={<BookingAddress />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("ClientDetailPage", () => {
  it.each([Role.Owner, Role.Artist])("%s: 'Book' opens the form with this client chosen, by id and never by name", async (role) => {
    const user = userEvent.setup();
    renderPage(role);
    await user.click(await screen.findByRole("button", { name: "Book" }));
    expect(screen.getByTestId("booking-address")).toHaveTextContent(`/appointments/new?client=${CLIENT_ID}`);
  });

  it.each([
    ["an archived client",                  { archivedAt: "2026-01-01T00:00:00Z" }],
    ["one whose data is being deleted",     { erasureRequestedAt: "2026-01-01T00:00:00Z" }],
  ])("%s can't be booked, so there is no 'Book'", async (_who, state) => {
    server.use(http.get(`http://localhost/api/v1/clients/${CLIENT_ID}`, () => HttpResponse.json({ ...CLIENT, ...state })));
    renderPage();
    expect(await screen.findByText("Ana Ferreira")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Book" })).not.toBeInTheDocument();
  });

  it("renders the client's name and contact info once loaded", async () => {
    renderPage();
    expect(await screen.findByText("Ana Ferreira")).toBeInTheDocument();
    expect(screen.getByText("ana.ferreira@ink-soul.test")).toBeInTheDocument();
    expect(screen.getByText("+351 912 111 222")).toBeInTheDocument();
  });

  it("shows 'Client not found.' when the client fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () => new HttpResponse(null, { status: 500 })),
    );
    renderPage();
    expect(await screen.findByText("Client not found.")).toBeInTheDocument();
  });

  it("'Clients' back button (not-found state) navigates to /clients", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () => new HttpResponse(null, { status: 500 })),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Client not found.");
    await user.click(screen.getByRole("button", { name: /back to clients/i }));
    expect(screen.getByTestId("list-page")).toBeInTheDocument();
  });

  it("'Clients' header button navigates to /clients", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("button", { name: /^clients$/i }));
    expect(screen.getByTestId("list-page")).toBeInTheDocument();
  });

  // ── Team notes (MESSAGES-REST P4) ────────────────────────────────────────────

  it("the Profile tab has the team's notes; the client themselves would not", async () => {
    renderPage(Role.Artist);
    expect(await screen.findByRole("heading", { name: "Team notes" })).toBeInTheDocument();
    expect(await screen.findByText("Prefers mornings.")).toBeInTheDocument();
    expect(screen.getByRole("textbox", { name: "New team note" })).toBeInTheDocument();
    cleanup();
    renderPage(Role.Client);
    await screen.findByText("Ana Ferreira");
    expect(screen.queryByRole("heading", { name: "Team notes" })).not.toBeInTheDocument();
  });

  it("while the client's data is being deleted, the notes take no new one", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () => HttpResponse.json({ ...CLIENT, erasureRequestedAt: "2026-12-20T09:00:00.000Z" })),
      http.get("http://localhost/api/v1/clients/:id/notes", () => HttpResponse.json([])),
    );
    renderPage();
    expect(await screen.findByText("No notes yet.")).toBeInTheDocument();
    expect(screen.queryByRole("textbox", { name: "New team note" })).not.toBeInTheDocument();
  });

  // ── Permissions ──────────────────────────────────────────────────────────────

  it("Artist role sees the 'Edit Profile' button", async () => {
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(screen.getByRole("button", { name: /edit profile/i })).toBeInTheDocument();
  });

  it("Client role does NOT see the 'Edit Profile' button", async () => {
    renderPage(Role.Client);
    await screen.findByText("Ana Ferreira");
    expect(screen.queryByRole("button", { name: /edit profile/i })).not.toBeInTheDocument();
  });

  it("shows 'Add Profile' instead of 'Edit Profile' when there is no profile yet", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id/profile", () =>
        HttpResponse.json(null, { status: 200 }),
      ),
    );
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(screen.getByRole("button", { name: /add profile/i })).toBeInTheDocument();
  });

  // ── Tabs: Profile ────────────────────────────────────────────────────────────

  it("Profile tab shows health details and a read-only body map", async () => {
    renderPage();
    await screen.findByText("Ana Ferreira");
    expect(screen.getByText("Latex")).toBeInTheDocument();
    expect(screen.getByText("None")).toBeInTheDocument();
    expect(await screen.findByText("Body Map")).toBeInTheDocument();
    // Read-only: the marked areas as a list, no checkboxes to change them.
    expect(screen.queryAllByRole("checkbox")).toHaveLength(0);
  });

  it("Profile tab shows 'No profile information yet.' when there is no profile", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id/profile", () =>
        HttpResponse.json(null, { status: 200 }),
      ),
    );
    renderPage();
    await screen.findByText("Ana Ferreira");
    expect(await screen.findByText("No profile information yet.")).toBeInTheDocument();
  });

  // RUN13: an artist sees health details and forms of their own clients only. For anyone else's client the API
  // answers 404 on the profile and leaves the forms out; the page shows one sentence instead, not an error.
  it("artist, not their client (profile 404): Profile and Forms tabs show the health-hidden sentence, no edit buttons", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id/profile", () => new HttpResponse(null, { status: 404 })),
      http.get("http://localhost/api/v1/intake-forms", () => HttpResponse.json([])),
      http.get("http://localhost/api/v1/consent-forms", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    const sentence = "Health details and forms are shown to the client's artist and the studio owner.";
    expect(await screen.findByText(sentence)).toBeInTheDocument();
    expect(screen.queryByText("Body Map")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /edit profile|add profile/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    await user.click(screen.getByRole("tab", { name: /^forms$/i }));
    expect(await screen.findByText(sentence)).toBeInTheDocument();
    expect(screen.queryByText("Intake Forms")).not.toBeInTheDocument();
    expect(screen.queryByText("No intake forms.")).not.toBeInTheDocument();
  });

  it("a profile failure that isn't a 404 still reads as an error, not as the health-hidden sentence", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id/profile", () => new HttpResponse(null, { status: 500 })),
    );
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load health details. Try again later.");
    expect(screen.queryByText(/shown to the client's artist and the studio owner/)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /edit profile|add profile/i })).not.toBeInTheDocument();
  });

  it("artist, their own client: health details and the Forms lists show as before", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(await screen.findByText("Latex")).toBeInTheDocument();
    expect(screen.queryByText(/shown to the client's artist and the studio owner/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("tab", { name: /^forms$/i }));
    expect(await screen.findByText("Intake Forms")).toBeInTheDocument();
  });

  it("Artist role can edit the body map and save changes", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await screen.findByText("Body Map");
    await user.click(screen.getByTestId("edit-body-map"));
    // C10: a named group, left/right stated as the client's, each area a labelled checkbox.
    const group = screen.getByRole("group", { name: "Body map areas" });
    expect(group).toHaveAccessibleDescription(/the client's own left and right/);
    await user.click(screen.getByRole("checkbox", { name: "Neck, front" }));
    expect(screen.getByRole("checkbox", { name: "Neck, front" })).toBeChecked();
    await user.click(screen.getByRole("button", { name: "Save" }));
    expect(await screen.findByTestId("edit-body-map")).toBeInTheDocument();
  });

  it("'Edit Profile' opens the profile edit form pre-filled with existing values", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("button", { name: /edit profile/i }));
    expect(screen.getByLabelText(/allergies/i)).toHaveValue("Latex");
    expect(screen.getByLabelText(/medical notes/i)).toHaveValue("None");
  });

  it("saving the profile form returns to the tabs view", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("button", { name: /edit profile/i }));
    await user.click(screen.getByRole("button", { name: /save profile/i }));
    expect(await screen.findByRole("tab", { name: /profile/i })).toBeInTheDocument();
  });

  it("failed profile save stays in edit mode and does not silently discard the draft", async () => {
    server.use(
      http.put("http://localhost/api/v1/clients/:id/profile", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 })),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("button", { name: /edit profile/i }));
    await user.click(screen.getByRole("button", { name: /save profile/i }));
    // Still on the edit form — a failed save must not silently exit edit mode.
    expect(await screen.findByRole("button", { name: /save profile/i })).toBeInTheDocument();
  });

  it("failed body map save stays in edit mode and does not silently discard the draft", async () => {
    server.use(
      http.patch("http://localhost/api/v1/clients/:id/profile/body-map", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 })),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await screen.findByText("Body Map");
    await user.click(screen.getByTestId("edit-body-map"));
    await user.click(screen.getByRole("button", { name: "Save" }));
    // Still in edit mode — a failed save must not silently exit edit mode.
    expect(await screen.findByRole("group", { name: "Body map areas" })).toBeInTheDocument();
    expect(screen.getByRole("checkbox", { name: "Chest, front" })).toBeInTheDocument();
  });

  it("'Cancel' while editing the profile returns to the tabs view without saving", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("button", { name: /edit profile/i }));
    await user.click(screen.getByRole("button", { name: /cancel/i }));
    expect(screen.getByRole("tab", { name: /profile/i })).toBeInTheDocument();
  });

  // ── Tabs: Tattoo History ─────────────────────────────────────────────────────

  it("Tattoo History tab renders the TattooHistorySection for this client", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /tattoo history/i }));
    expect(await screen.findByText("Rose on forearm")).toBeInTheDocument();
  });

  // ── Tabs: Cross-Studio ───────────────────────────────────────────────────────

  it("does not show the Cross-Studio tab when there is no portable profile", async () => {
    renderPage();
    await screen.findByText("Ana Ferreira");
    expect(screen.queryByRole("tab", { name: /cross-studio/i })).not.toBeInTheDocument();
  });

  it("shows the Cross-Studio tab with shared tattoo history when a portable profile exists", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:userId/portable-profile", () =>
        HttpResponse.json(PORTABLE_PROFILE),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    const tab = await screen.findByRole("tab", { name: /cross-studio/i });
    await user.click(tab);
    expect(await screen.findByText(/skull from another studio/i)).toBeInTheDocument();
    expect(screen.getByText(/joana/i)).toBeInTheDocument();
  });

  it("Cross-Studio tab shows empty state when tattooHistory is empty", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:userId/portable-profile", () =>
        HttpResponse.json({ ...PORTABLE_PROFILE, tattooHistory: [] }),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    const tab = await screen.findByRole("tab", { name: /cross-studio/i });
    await user.click(tab);
    expect(await screen.findByText("No cross-studio history available.")).toBeInTheDocument();
  });

  // ── Tabs: Forms ──────────────────────────────────────────────────────────────

  it("Forms tab lists intake and consent forms with links to their detail pages", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /^forms$/i }));
    await screen.findByText("Intake Forms");
    const intakeLink = screen.getByRole("link", { name: new RegExp(viewerDay("2026-01-05T00:00:00.000Z")) });
    expect(intakeLink).toHaveAttribute("href", `/forms/intake/${INTAKE_FORM.id}`);
    const consentLink = screen.getByRole("link", { name: new RegExp(viewerDay("2026-01-06T00:00:00.000Z")) });
    expect(consentLink).toHaveAttribute("href", `/forms/consent/${CONSENT_FORM.id}`);
  });

  it("Forms tab shows empty states when there are no forms", async () => {
    server.use(
      http.get("http://localhost/api/v1/intake-forms", () => HttpResponse.json([])),
      http.get("http://localhost/api/v1/consent-forms", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /^forms$/i }));
    expect(await screen.findByText("No intake forms.")).toBeInTheDocument();
    expect(screen.getByText("No consent forms.")).toBeInTheDocument();
  });

  // ── Tabs: Appointments ───────────────────────────────────────────────────────

  it("Appointments tab lists this client's appointments with status badges", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /appointments/i }));
    const link = await screen.findByRole("link", { name: /confirmed/i });
    expect(link).toHaveAttribute("href", `/appointments/${APPOINTMENT.id}`);
    expect(within(link).getByText("Confirmed")).toBeInTheDocument();
    expect(within(link).getByText("120 min")).toBeInTheDocument();
  });

  it("an appointment's date is on the studio's calendar, not the viewer's (S01)", async () => {
    // 12:00 UTC on 24 Nov is 02:00 on 25 Nov in Kiritimati (UTC+14). The browser's zone (UTC in CI, Paris here)
    // would say 24 Nov.
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ id: "s-001", timezone: "Pacific/Kiritimati", currency: "EUR", countryCode: "AL" })),
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPOINTMENT, date: "2026-11-24T12:00:00.000Z", endDate: "2026-11-24T14:00:00.000Z" }])),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /appointments/i }));
    const link = await screen.findByRole("link", { name: /confirmed/i });
    expect(await within(link).findByText("25 Nov 2026")).toBeInTheDocument();
  });

  it("a shared tattoo record's date is a date, not an instant: west of UTC it is not the day before", async () => {
    // Stored as UTC midnight on 1 Nov 2024. Printed in Pago Pago's zone (UTC-11) it would read 31 Oct.
    await withViewerZone("Pacific/Pago_Pago", async () => {
      server.use(
        http.get("http://localhost/api/v1/clients/:userId/portable-profile", () => HttpResponse.json(PORTABLE_PROFILE)),
      );
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Ana Ferreira");
      await user.click(await screen.findByRole("tab", { name: /cross-studio/i }));
      expect(await screen.findByText("1 Nov 2024")).toBeInTheDocument();
      expect(screen.queryByText("31 Oct 2024")).not.toBeInTheDocument();
    });
  });

  it("Appointments tab filters out appointments belonging to other clients", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT, { ...APPOINTMENT, id: "appt-other", clientId: "someone-else" }]),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /appointments/i }));
    expect(await screen.findAllByRole("link")).toHaveLength(1);
  });

  it("Appointments tab shows empty state when there are none", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Ana Ferreira");
    await user.click(screen.getByRole("tab", { name: /appointments/i }));
    expect(await screen.findByText("No appointments found.")).toBeInTheDocument();
  });

  // ── Assigned artist ──────────────────────────────────────────────────────────

  it("Owner sees an editable assigned-artist select, and changing it saves and shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("Ana Ferreira");

    const artistSelect = screen.getByLabelText("Assigned artist");
    expect(artistSelect).toBeInTheDocument();

    await user.click(artistSelect);
    await user.click(await screen.findByRole("option", { name: "Unassigned" }));

    expect(await screen.findByText("Assigned artist updated.")).toBeInTheDocument();
  });

  it("Non-owner (artist) sees plain read-only assigned-artist text, not a select", async () => {
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");

    expect(screen.queryByLabelText("Assigned artist")).not.toBeInTheDocument();
    expect(screen.getByText("Marta Reis")).toBeInTheDocument();
  });

  it("Non-owner sees 'Unassigned' when the client has no artist", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () =>
        HttpResponse.json({ ...CLIENT, artistId: null, artistName: null })),
    );
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");

    expect(screen.getByText("Unassigned")).toBeInTheDocument();
  });

  // ── Send Reminder ───────────────────────────────────────────────────────────

  it("artist sees 'Send Reminder' button on the client's page", async () => {
    renderPage(Role.Artist);
    expect(await screen.findByRole("button", { name: /send reminder/i })).toBeInTheDocument();
  });

  it("clicking 'Send Reminder' opens the reminder dialog scoped to this client", async () => {
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await user.click(await screen.findByRole("button", { name: /send reminder/i }));

    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText(/send reminder/i)).toBeInTheDocument();
    expect(within(dialog).queryByLabelText(/^name$/i)).not.toBeInTheDocument();
  });

  // ── Erase client data (owner-initiated GDPR erasure) ────────────────────────

  it("Owner sees the 'Erase client data' section; non-owner (artist) does not", async () => {
    renderPage(Role.Owner);
    expect(await screen.findByRole("button", { name: /erase client data/i })).toBeInTheDocument();

    cleanup();
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(screen.queryByRole("button", { name: /erase client data/i })).not.toBeInTheDocument();
  });

  it("'Erase client data' confirm button stays disabled until the client's name is typed exactly", async () => {
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await user.click(await screen.findByRole("button", { name: /erase client data/i }));

    const dialog = screen.getByRole("dialog");
    const confirmButton = within(dialog).getByRole("button", { name: /erase client data/i });
    expect(confirmButton).toBeDisabled();

    await user.type(within(dialog).getByLabelText(/type ana ferreira to confirm/i), "wrong name");
    expect(confirmButton).toBeDisabled();
  });

  it("confirming erasure with the exact name calls the endpoint and shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await user.click(await screen.findByRole("button", { name: /erase client data/i }));

    const dialog = screen.getByRole("dialog");
    await user.type(within(dialog).getByLabelText(/type ana ferreira to confirm/i), "Ana Ferreira");
    await user.click(within(dialog).getByRole("button", { name: /erase client data/i }));

    expect(await screen.findByText("Client data has been scheduled for deletion.")).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("failed erasure request shows an error toast and keeps the dialog open", async () => {
    server.use(
      http.post("http://localhost/api/v1/clients/:id/erase-data", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 })),
    );
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await user.click(await screen.findByRole("button", { name: /erase client data/i }));

    const dialog = screen.getByRole("dialog");
    await user.type(within(dialog).getByLabelText(/type ana ferreira to confirm/i), "Ana Ferreira");
    await user.click(within(dialog).getByRole("button", { name: /erase client data/i }));

    expect(
      await screen.findByText(/couldn't erase this client's data/i),
    ).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  it("shows an erasure-pending banner instead of the button once erasure has been requested", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () =>
        HttpResponse.json({ ...CLIENT, erasureRequestedAt: "2026-09-01T00:00:00.000Z" })),
    );
    renderPage(Role.Owner);
    await screen.findByText("Ana Ferreira");

    expect(await screen.findByText(new RegExp(`data erasure requested on ${viewerDay("2026-09-01T00:00:00.000Z")}`, "i"))).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /erase client data/i })).not.toBeInTheDocument();
  });

  it("shows a 'Cancel erasure request' button in the pending-erasure banner, and confirming it calls the endpoint", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () =>
        HttpResponse.json({ ...CLIENT, erasureRequestedAt: "2026-09-01T00:00:00.000Z" })),
    );
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("Ana Ferreira");

    await user.click(await screen.findByRole("button", { name: /cancel erasure request/i }));
    const dialog = screen.getByRole("alertdialog");
    await user.click(within(dialog).getByRole("button", { name: /cancel erasure request/i }));

    expect(
      await screen.findByText(/erasure request cancelled/i),
    ).toBeInTheDocument();
  });

  // ── Archive / restore ────────────────────────────────────────────────────────

  it("Artist (canEdit) sees an 'Archive' action; a non-editing role does not", async () => {
    renderPage(Role.Artist);
    await screen.findByText("Ana Ferreira");
    expect(screen.getByRole("button", { name: /^archive$/i })).toBeInTheDocument();

    cleanup();
    renderPage(Role.Client);
    await screen.findByText("Ana Ferreira");
    expect(screen.queryByRole("button", { name: /^archive$/i })).not.toBeInTheDocument();
  });

  it("confirming Archive calls the archive endpoint and shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("Ana Ferreira");

    await user.click(screen.getByRole("button", { name: /^archive$/i }));
    const dialog = screen.getByRole("alertdialog");
    await user.click(within(dialog).getByRole("button", { name: /^archive$/i }));

    expect(await screen.findByText("Client archived.")).toBeInTheDocument();
  });

  it("shows a 'Restore' action once the client is archived", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients/:id", () =>
        HttpResponse.json({ ...CLIENT, archivedAt: "2026-09-10T00:00:00.000Z" })),
    );
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("Ana Ferreira");

    expect(screen.queryByRole("button", { name: /^archive$/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^restore$/i }));
    const dialog = screen.getByRole("alertdialog");
    await user.click(within(dialog).getByRole("button", { name: /^restore$/i }));

    expect(await screen.findByText("Client restored.")).toBeInTheDocument();
  });
});

describe("D05 phase 4b: write controls during a support session", () => {
  afterEach(() => { supportSession = false; });

  it("a write control is shown but turned off, saying why, during a support session, and on outside one", async () => {
    supportSession = true;
    const first = renderPage();
    await Promise.resolve();
    const gated = await screen.findByRole("button", { name: /send reminder/i }, { timeout: 5000 });
    expect(gated).toHaveAttribute("aria-disabled", "true");
    expect(gated).toHaveAccessibleDescription(
      "This is a read-only support session: changes are turned off. End the session to make changes as yourself.");
    void first;
    cleanup();

    supportSession = false;
    renderPage();
    await Promise.resolve();
    const open = await screen.findByRole("button", { name: /send reminder/i }, { timeout: 5000 });
    expect(open).not.toHaveAttribute("aria-disabled", "true");
  });
});
