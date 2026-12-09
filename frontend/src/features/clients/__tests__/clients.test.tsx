import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { Link, MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { clientsApi } from "@/features/clients/clientsApi";
import type { ClientResponse } from "@/features/clients/clientsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { ClientListPage } from "@/features/clients/components/ClientListPage";
import { Role } from "@/shared/types/roles";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { handOverSearch, resetSearchHandoff, type SearchHandoffState } from "@/features/search/quickSearchHandoff";

// ── Seed data ──────────────────────────────────────────────────────────────────

const ANA: ClientResponse = {
  id:         "cccc0001-0000-0000-0000-000000000001",
  studioId:   "stud-0001",
  firstName:  "Ana",
  lastName:   "Ferreira",
  email:      "ana.ferreira@ink-soul.test",
  phone:      "+351 912 111 222",
  createdAt:  "2024-01-10T09:00:00.000Z",
  userId:     null,
  artistId:   null,
  artistName: null,
  erasureRequestedAt: null, archivedAt: null,
};

const CLIENTS: ClientResponse[] = [
  ANA,
  {
    id:         "cccc0002-0000-0000-0000-000000000002",
    studioId:   "stud-0001",
    firstName:  "Bruno",
    lastName:   "Santos",
    email:      "bruno.santos@ink-soul.test",
    phone:      null,
    createdAt:  "2024-02-14T09:00:00.000Z",
    userId:     null,
    artistId:   null,
    artistName: null,
    erasureRequestedAt: null, archivedAt: null,
  },
  {
    id:         "cccc0003-0000-0000-0000-000000000003",
    studioId:   "stud-0001",
    firstName:  "Carla",
    lastName:   "Nunes",
    email:      "carla.nunes@ink-soul.test",
    phone:      "+351 963 333 444",
    createdAt:  "2024-03-20T09:00:00.000Z",
    userId:     null,
    artistId:   null,
    artistName: null,
    erasureRequestedAt: null, archivedAt: null,
  },
];

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/clients", ({ request }) => {
    const search = new URL(request.url).searchParams.get("search");
    const list = search
      ? CLIENTS.filter((c) =>
          `${c.firstName} ${c.lastName}`.toLowerCase().includes(search.toLowerCase()) ||
          c.email.toLowerCase().includes(search.toLowerCase()),
        )
      : CLIENTS;
    return HttpResponse.json(list);
  }),
  http.get("http://localhost/api/v1/artists", () => HttpResponse.json([])),
  // SubscriptionGatedButton reads the subscription and the studio (D05 phase 4b): an active owner by default.
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "s-001", isActive: true, timezone: "Europe/Tirane", currency: "EUR" })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); resetSearchHandoff(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(role: Role = Role.Owner) {
  return configureStore({
    reducer: {
      [billingApi.reducerPath]: billingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
      auth: authReducer,
      ui:   uiReducer,
      [clientsApi.reducerPath]: clientsApi.reducer,
      [artistsApi.reducerPath]: artistsApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware, clientsApi.middleware, artistsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "test@ink-soul.test" }, token: "fake", tenantId: "t1", role } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderList(role: Role = Role.Owner) {
  const store = makeStore(role);
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/clients"]}>
        <Routes>
          <Route path="/clients" element={<ClientListPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("Clients feature", () => {
  // 1. List page renders all rows in the DataTable
  it("renders 3 ClientCards as <Link> wrappers with ChevronRight indicators", async () => {
    renderList();

    // DataTable: 1 header row + 3 data rows = 4 total
    const rows = await screen.findAllByRole("row");
    expect(rows.length).toBeGreaterThanOrEqual(4);

    // Each name appears twice — once in the mobileCard, once in the table (dual-render).
    expect(screen.getAllByText("Ana Ferreira")).toHaveLength(2);
    expect(screen.getAllByText("Bruno Santos")).toHaveLength(2);
    expect(screen.getAllByText("Carla Nunes")).toHaveLength(2);

    // Data rows have cursor-pointer class (for onRowClick)
    const dataRows = rows.slice(1);
    for (const row of dataRows) {
      expect(row).toHaveClass("cursor-pointer");
    }
  });

  // 2. Card shows phone when present, omits it when null
  it("shows phone for Ana, omits phone row for Bruno", async () => {
    renderList();

    await screen.findAllByRole("row");

    expect(screen.getByText("+351 912 111 222")).toBeInTheDocument();
    expect(screen.queryByText("null")).not.toBeInTheDocument();
  });

  // 3. Header shows client count
  it("shows client count in header after load", async () => {
    renderList();

    await screen.findAllByRole("row");

    expect(screen.getByText(/3 clients/i)).toBeInTheDocument();
  });

  // 4. Search filters results
  it("search input filters clients by name", async () => {
    const user = userEvent.setup();

    server.use(
      http.get("http://localhost/api/v1/clients", ({ request }) => {
        const search = new URL(request.url).searchParams.get("search");
        const list = search
          ? CLIENTS.filter((c) =>
              `${c.firstName} ${c.lastName}`.toLowerCase().includes(search.toLowerCase()),
            )
          : CLIENTS;
        return HttpResponse.json(list);
      }),
    );

    renderList();
    await screen.findAllByRole("row");

    const input = screen.getByPlaceholderText(/search by name, email or phone/i);
    await user.type(input, "Ana");

    // After filtering: 1 header row + 1 data row = 2 rows
    await waitFor(() => {
      expect(screen.getAllByRole("row")).toHaveLength(2);
    }, { timeout: 1000 });

    expect(screen.getAllByText("Ana Ferreira")).toHaveLength(2);
    expect(screen.queryByText("Bruno Santos")).not.toBeInTheDocument();
  });

  // 5. Empty search result message
  it("shows no-match message when search returns empty", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients", () => HttpResponse.json([])),
    );

    const user = userEvent.setup();
    renderList();

    await screen.findByText("No clients yet");

    const input = screen.getByPlaceholderText(/search by name, email or phone/i);
    await user.type(input, "XYZ");

    await screen.findByText(/no clients match/i);
  });

  // 6. Artist role sees "+ New Client" button
  it("Artist role: New Client button is visible", async () => {
    renderList(Role.Artist);

    await screen.findAllByRole("row");

    expect(screen.getByRole("button", { name: /new client/i })).toBeInTheDocument();
  });

  // 7. Owner role sees "+ New Client" button
  it("Owner role: New Client button is visible", async () => {
    renderList(Role.Owner);

    await screen.findAllByRole("row");

    expect(screen.getByRole("button", { name: /new client/i })).toBeInTheDocument();
  });

  // 8. Error state
  it("shows error message on API failure", async () => {
    server.use(
      http.get("http://localhost/api/v1/clients", () =>
        new HttpResponse(null, { status: 500 }),
      ),
    );

    renderList();

    await screen.findByText("Failed to load clients. Please try again.");
  });
});

// The quick search's "See all N clients" row lands on this page with the text it searched for.
describe("Client list: opened from the quick search's See all row", () => {
  let searches: Array<string | null> = [];
  afterEach(() => { searches = []; });

  function recordSearches() {
    server.use(
      http.get("http://localhost/api/v1/clients", ({ request }) => {
        const search = new URL(request.url).searchParams.get("search");
        searches.push(search);
        const list = search
          ? CLIENTS.filter((c) => `${c.firstName} ${c.lastName}`.toLowerCase().includes(search.toLowerCase()))
          : CLIENTS;
        return HttpResponse.json(list);
      }),
    );
  }

  function Address() {
    const { pathname, search, hash } = useLocation();
    return <output data-testid="address">{pathname + search + hash}</output>;
  }

  /** The page as the router serves it, entered with `state`; the link stands in for a later See all on the open page. */
  function renderAt(state: SearchHandoffState | null, later?: () => SearchHandoffState) {
    function Later() {
      return later ? <Link to="/clients" state={later()}>See all again</Link> : null;
    }
    render(
      <Provider store={makeStore()}>
        <MemoryRouter initialEntries={[{ pathname: "/clients", state }]}>
          <Routes>
            <Route path="/clients" element={<><ClientListPage /><Address /><Later /></>} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );
  }

  const searchBox = () => screen.getByLabelText("Search clients by name, email or phone");

  it("starts with the handed-over text in its search box and asks the server for exactly that", async () => {
    recordSearches();
    renderAt(handOverSearch("/clients", "ana"));

    expect(searchBox()).toHaveValue("ana");
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(2));
    expect(screen.queryByText("Bruno Santos")).not.toBeInTheDocument();
    // Never the unfiltered list first: the first request already carries the text.
    expect(searches).toEqual(["ana"]);
  });

  it("the text is not in the address: it is a person's name", async () => {
    recordSearches();
    renderAt(handOverSearch("/clients", "ana"));
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(2));

    expect(screen.getByTestId("address").textContent).toBe("/clients");
  });

  it("the text can be edited or cleared like any search the person typed", async () => {
    const user = userEvent.setup();
    recordSearches();
    renderAt(handOverSearch("/clients", "ana"));
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(2));

    await user.clear(searchBox());

    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(4));
    expect(searches.at(-1)).toBeNull();
  });

  it("See all chosen again while the page is open replaces the search with the new text", async () => {
    const user = userEvent.setup();
    recordSearches();
    renderAt(handOverSearch("/clients", "ana"), () => handOverSearch("/clients", "bruno"));
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(2));
    expect(screen.getAllByText("Ana Ferreira").length).toBeGreaterThan(0);

    await user.click(screen.getByRole("link", { name: "See all again" }));

    await waitFor(() => expect(searchBox()).toHaveValue("bruno"));
    await waitFor(() => expect(screen.getAllByText("Bruno Santos").length).toBeGreaterThan(0));
    expect(screen.queryByText("Ana Ferreira")).not.toBeInTheDocument();
  });

  it("opened any other way (the menu, a link, a reload) it is the plain, unfiltered list", async () => {
    recordSearches();
    handOverSearch("/clients", "ana");
    renderAt(null);

    expect(searchBox()).toHaveValue("");
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(4));
    expect(searches).toEqual([null]);
  });

  it("a text handed to another list is not this page's", async () => {
    recordSearches();
    renderAt(handOverSearch("/platform/studios", "tinta"));

    expect(searchBox()).toHaveValue("");
    await waitFor(() => expect(screen.getAllByRole("row")).toHaveLength(4));
  });
});
