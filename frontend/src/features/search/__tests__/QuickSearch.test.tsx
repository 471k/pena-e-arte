import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, within, waitFor, act } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { platformApi } from "@/features/platform/platformApi";
import { OPEN_HELP_ARTICLE_EVENT, OPEN_HELP_SEARCH_EVENT } from "@/features/help/openHelpArticle";
import * as helpText from "@/features/help/helpContent";
import { HELP_ARTICLES } from "@/features/help/helpContent";
import { resetHelpContentForTests } from "@/features/help/loadHelpContent";
import { searchHelp } from "@/features/help/helpSearch";
import { searchApi, type QuickSearchResponse } from "../searchApi";
import { readSearchHandoff, resetSearchHandoff } from "../quickSearchHandoff";
import { QuickSearch } from "../components/QuickSearch";
import { useQuickSearch } from "../useQuickSearch";
import { SidebarNav } from "@/shared/components/SidebarNav";
import type { NavSection } from "@/shared/types/navItem";
import { Role } from "@/shared/types/roles";

// PB4: the staff quick search. One box, four groups. These tests drive it the way a person does: the shortcut or
// the Search row opens it, typing fills the groups, the arrows and Enter (or a click) open a result.

const API = "http://localhost/api/v1";

const SECTIONS: NavSection[] = [
  {
    id: "main",
    entries: [
      { label: "Today", href: "/today", icon: null },
      { label: "Schedule", href: "/schedule", icon: null },
      { label: "Clients", href: "/clients", icon: null },
      {
        id: "forms", label: "Forms", icon: null,
        children: [
          { label: "Intake", href: "/forms/intake", icon: null },
          { label: "Consent", href: "/forms/consent", icon: null },
        ],
      },
    ],
  },
];

const ANA: QuickSearchResponse = {
  clients: [
    { id: "c-ana", name: "Ana Kola", phoneLast4: "4567", maskedEmail: "a•••@example.com" },
    { id: "c-anab", name: "Anabela Costa", phoneLast4: null, maskedEmail: "b•••@example.com" },
  ],
  appointments: [
    { id: "a-1", clientName: "Ana Kola", date: "2026-12-10T13:00:00Z", serviceName: "Linework" },
  ],
};
const NOTHING: QuickSearchResponse = { clients: [], appointments: [] };

// Twelve clients called Kola, of whom the server sends five: the group ends with "See all 12 clients".
const KOLA: QuickSearchResponse = {
  clients: ["Ana", "Besa", "Dea", "Era", "Lea"].map((first, i) => ({
    id: `c-kola-${i}`, name: `${first} Kola`, phoneLast4: null, maskedEmail: `${first[0].toLowerCase()}•••@example.com`,
  })),
  appointments: Array.from({ length: 5 }, (_, i) => ({
    id: `a-kola-${i}`, clientName: "Ana Kola", date: `2026-12-1${i}T13:00:00Z`, serviceName: null,
  })),
  clientTotal: 12,
};

/** A menu without the Clients page: whoever has it must not be offered the client list. */
const SECTIONS_WITHOUT_CLIENTS: NavSection[] = [
  { id: "main", entries: [{ label: "Today", href: "/today", icon: null }, { label: "Schedule", href: "/schedule", icon: null }] },
];

const ADMIN_SECTIONS: NavSection[] = [
  {
    id: "main",
    entries: [
      { label: "Dashboard", href: "/platform", icon: null },
      { label: "Studios", href: "/platform/studios", icon: null },
    ],
  },
];

let asked: string[] = [];
let studioSearches: unknown[] = [];

const server = setupServer(
  http.get(`${API}/search`, ({ request }) => {
    const q = new URL(request.url).searchParams.get("q") ?? "";
    asked.push(q);
    if (q.toLowerCase() === "kola") return HttpResponse.json(KOLA);
    return HttpResponse.json(q.toLowerCase().startsWith("an") ? ANA : NOTHING);
  }),
  http.get(`${API}/studios/me`, () => HttpResponse.json({ id: "s-1", name: "Tinta", timezone: "Europe/Tirane", countryCode: "AL", currency: "EUR" })),
  http.post(`${API}/platform/studios/search`, async ({ request }) => {
    studioSearches.push(await request.json());
    return HttpResponse.json({
      items: [{ id: "st-1", name: "Tinta e Alma", slug: "tinta", city: "Tirana", isActive: true, subscriptionStatus: "Active", planName: "Studio" }],
      totalCount: 1, unfilteredCount: 9, page: 1, pageSize: 5,
    });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  asked = [];
  studioSearches = [];
  resetSearchHandoff();
});
afterAll(() => server.close());

function Where() {
  const { pathname, search, hash, state } = useLocation();
  return (
    <>
      <p data-testid="where">{pathname}</p>
      {/* Everything of the address a browser would show, keep in history or send as a referrer. */}
      <p data-testid="url">{pathname + search + hash}</p>
      {/* What the list page at this path would start its search box with. */}
      <p data-testid="handed">{readSearchHandoff(pathname, state)?.text ?? ""}</p>
    </>
  );
}

function Shell({ scope, sections }: { scope: "studio" | "platform"; sections: NavSection[] }) {
  const quickSearch = useQuickSearch();
  return (
    <>
      <SidebarNav sections={sections} search={{ onOpen: quickSearch.show, shortcut: "Ctrl K", tourId: "owner-quick-search-nav" }} />
      <input aria-label="Some field on the page" />
      <QuickSearch open={quickSearch.open} onOpenChange={quickSearch.setOpen} sections={sections} scope={scope} />
      <Where />
    </>
  );
}

function renderShell(role: Role = Role.Owner, scope: "studio" | "platform" = "studio", sections: NavSection[] = SECTIONS) {
  const store = configureStore({
    reducer: {
      auth: authReducer, ui: uiReducer,
      [searchApi.reducerPath]: searchApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
      [platformApi.reducerPath]: platformApi.reducer,
    },
    middleware: (gd) => gd().concat(searchApi.middleware, studiosApi.middleware, platformApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-1", email: "owner@test.com" }, token: "fake", tenantId: "s-1", role, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/dashboard"]}>
        <Routes>
          <Route path="*" element={<Shell scope={scope} sections={sections} />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

const box = () => screen.findByRole("combobox");
const options = () => screen.getAllByRole("option").map((o) => o.textContent);
const group = (name: string) => screen.getByRole("group", { name });

async function openAndType(text: string) {
  await userEvent.click(screen.getByRole("button", { name: /^Search/ }));
  await userEvent.type(await box(), text);
}

describe("QuickSearch: opening and closing", () => {
  it("Ctrl K opens it from anywhere, even while typing in a field, and focus lands in the box", async () => {
    renderShell();
    await userEvent.click(screen.getByLabelText("Some field on the page"));

    await userEvent.keyboard("{Control>}k{/Control}");

    expect(await box()).toHaveFocus();
    expect(screen.getByRole("dialog", { name: "Search" })).toBeInTheDocument();
  });

  it("⌘K opens it too, and the same keys close it again", async () => {
    renderShell();

    await userEvent.keyboard("{Meta>}k{/Meta}");
    expect(await box()).toBeInTheDocument();

    await userEvent.keyboard("{Meta>}k{/Meta}");
    await waitFor(() => expect(screen.queryByRole("combobox")).toBeNull());
  });

  it("Ctrl Shift K is somebody else's shortcut", async () => {
    renderShell();

    await userEvent.keyboard("{Control>}{Shift>}k{/Shift}{/Control}");

    expect(screen.queryByRole("combobox")).toBeNull();
  });

  it("the Search row in the menu opens it; Esc closes it and focus goes back to that row", async () => {
    renderShell();
    const row = screen.getByRole("button", { name: /^Search/ });

    await userEvent.click(row);
    expect(await box()).toHaveFocus();

    await userEvent.keyboard("{Escape}");

    await waitFor(() => expect(screen.queryByRole("combobox")).toBeNull());
    expect(row).toHaveFocus();
  });

  it("every opening starts empty", async () => {
    renderShell();
    await openAndType("ana");
    await screen.findByRole("option", { name: /Ana Kola.*phone ending/ });

    await userEvent.keyboard("{Escape}");
    await userEvent.click(screen.getByRole("button", { name: /^Search/ }));

    expect(await box()).toHaveValue("");
    expect(screen.queryByRole("option")).toBeNull();
  });
});

describe("QuickSearch: what it finds", () => {
  it("says what it does until two characters are typed, and asks the server nothing", async () => {
    renderShell();
    await openAndType("a");

    expect(screen.getByText("Type at least 2 characters to find clients, upcoming appointments, pages and help articles.")).toBeInTheDocument();
    await new Promise((resolve) => setTimeout(resolve, 300));
    expect(asked).toEqual([]);
    expect(await box()).toHaveAttribute("aria-expanded", "false");
  });

  it("groups clients, upcoming appointments, pages and help articles, in that order", async () => {
    renderShell();
    await openAndType("an");
    await screen.findByRole("group", { name: "Clients" });

    const labels = screen.getAllByRole("group").map((g) => document.getElementById(g.getAttribute("aria-labelledby")!)?.textContent);
    expect(labels.slice(0, 2)).toEqual(["Clients", "Upcoming appointments"]);
    expect(within(group("Clients")).getAllByRole("option")).toHaveLength(2);
    expect(within(group("Upcoming appointments")).getAllByRole("option")).toHaveLength(1);
  });

  it("a client row shows the shortened contact details the server sent, and nothing else", async () => {
    renderShell();
    await openAndType("ana");

    const row = await screen.findByRole("option", { name: /Ana Kola.*phone ending/ });
    expect(row).toHaveTextContent("Ana Kola");
    expect(row).toHaveTextContent("a•••@example.com · phone ending 4567");
    // No phone on file: only the email.
    expect(screen.getByRole("option", { name: /Anabela Costa/ })).not.toHaveTextContent("phone ending");
  });

  it("an appointment row shows the time in the studio's zone, and the service", async () => {
    renderShell();
    await openAndType("ana");
    await screen.findByRole("group", { name: "Upcoming appointments" });

    // 13:00 UTC on 10 Dec is 14:00 in Tirana.
    await waitFor(() =>
      expect(within(group("Upcoming appointments")).getByRole("option")).toHaveTextContent(/Thu,? 10 Dec,? 14:00 · Linework/));
  });

  it("pages come from the role's own menu, with the group a nested page sits in", async () => {
    renderShell();
    await openAndType("inta");

    const pages = await screen.findByRole("group", { name: "Pages" });
    const row = within(pages).getByRole("option");
    expect(row).toHaveTextContent("Intake");
    expect(row).toHaveTextContent("Forms");
  });

  it("the server is asked once typing pauses, not on every key", async () => {
    renderShell();
    await openAndType("anab");
    await screen.findByRole("group", { name: "Clients" });

    expect(asked).toEqual(["anab"]);
  });

  it("nothing anywhere: says so with the text that was typed", async () => {
    renderShell();
    await openAndType("zzqx");

    await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent('No matches for "zzqx".'));
    // Once on screen, once announced; the visible copy is hidden from assistive technology so it isn't read twice.
    const copies = screen.getAllByText('No matches for "zzqx".');
    expect(copies).toHaveLength(2);
    expect(copies.filter((el) => el.getAttribute("aria-hidden") === "true")).toHaveLength(1);
    expect(screen.queryByRole("option")).toBeNull();
  });

  it("while the server is still answering it says it is searching, then announces the count", async () => {
    server.use(http.get(`${API}/search`, async () => { await delay(250); return HttpResponse.json(ANA); }));
    renderShell();
    await openAndType("zzan");

    expect(await screen.findByText("Searching…")).toBeInTheDocument();
    expect(screen.getByRole("status")).toBeEmptyDOMElement();

    await screen.findByRole("group", { name: "Clients" });
    expect(screen.getByRole("status")).toHaveTextContent("3 results.");
  });

  it("a server error says clients and appointments couldn't be searched, keeps pages, and can be retried", async () => {
    let fail = true;
    server.use(http.get(`${API}/search`, () => (fail ? HttpResponse.json({ message: "boom" }, { status: 500 }) : HttpResponse.json(ANA))));
    renderShell();
    await openAndType("clients");

    expect(await screen.findByRole("alert")).toHaveTextContent("Clients and appointments couldn't be searched. Check your connection and try again.");
    expect(within(group("Pages")).getByRole("option")).toHaveTextContent("Clients");

    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    await screen.findByRole("group", { name: "Clients" });
    expect(screen.queryByRole("alert")).toBeNull();
  });
});

describe("QuickSearch: keyboard and pointer", () => {
  it("the first result is highlighted; the arrows move it, wrap at the ends, and the box keeps focus", async () => {
    renderShell();
    await openAndType("ana");
    await screen.findByRole("group", { name: "Upcoming appointments" });
    const input = await box();
    const selected = () => screen.getByRole("option", { selected: true });

    expect(selected()).toHaveTextContent("Ana Kola");
    expect(input).toHaveAttribute("aria-activedescendant", selected().id);

    await userEvent.keyboard("{ArrowDown}");
    expect(selected()).toHaveTextContent("Anabela Costa");
    expect(input).toHaveAttribute("aria-activedescendant", selected().id);

    await userEvent.keyboard("{ArrowUp}{ArrowUp}");
    // Wrapped to the last result.
    expect(selected().id).toBe(screen.getAllByRole("option").at(-1)!.id);

    await userEvent.keyboard("{Home}");
    expect(selected()).toHaveTextContent("Ana Kola");
    expect(input).toHaveFocus();
  });

  it("Enter opens the highlighted client and closes the search", async () => {
    renderShell();
    await openAndType("ana");
    await screen.findByRole("group", { name: "Clients" });

    await userEvent.keyboard("{ArrowDown}{Enter}");

    await waitFor(() => expect(screen.getByTestId("where")).toHaveTextContent("/clients/c-anab"));
    expect(screen.queryByRole("combobox")).toBeNull();
  });

  it("a click opens an appointment", async () => {
    renderShell();
    await openAndType("ana");
    const appointments = await screen.findByRole("group", { name: "Upcoming appointments" });

    await userEvent.click(within(appointments).getByRole("option"));

    await waitFor(() => expect(screen.getByTestId("where")).toHaveTextContent("/appointments/a-1"));
  });

  it("a page result goes to that page", async () => {
    renderShell();
    await openAndType("sched");
    await screen.findByRole("group", { name: "Pages" });

    await userEvent.keyboard("{Enter}");

    await waitFor(() => expect(screen.getByTestId("where")).toHaveTextContent("/schedule"));
  });

  it("a help article result closes the search and asks Help to open that article", async () => {
    const opened = vi.fn();
    const listener = (e: Event) => opened((e as CustomEvent<string>).detail);
    window.addEventListener(OPEN_HELP_ARTICLE_EVENT, listener);
    renderShell();
    await openAndType("quick search");

    const help = await screen.findByRole("group", { name: "Help articles" });
    await userEvent.click(within(help).getAllByRole("option")[0]);

    expect(opened).toHaveBeenCalledWith("staff-quick-search");
    await waitFor(() => expect(screen.queryByRole("combobox")).toBeNull());
    expect(screen.getByTestId("where")).toHaveTextContent("/dashboard");
    window.removeEventListener(OPEN_HELP_ARTICLE_EVENT, listener);
  });

  it("typing again puts the highlight back on the first result", async () => {
    renderShell();
    await openAndType("an");
    await screen.findByRole("group", { name: "Clients" });
    await userEvent.keyboard("{ArrowDown}{ArrowDown}");

    await userEvent.type(await box(), "a");
    await screen.findByRole("group", { name: "Clients" });

    expect(options()[0]).toContain("Ana Kola");
    expect(screen.getByRole("option", { selected: true })).toHaveTextContent("Ana Kola");
  });
});

describe("QuickSearch: platform admin", () => {
  it("finds studios by name (five at most, by name) and never asks for a studio's clients", async () => {
    renderShell(Role.Admin, "platform");
    await openAndType("tinta");

    const studios = await screen.findByRole("group", { name: "Studios" });
    expect(within(studios).getByRole("option")).toHaveTextContent("Tinta e Alma");
    expect(within(studios).getByRole("option")).toHaveTextContent("Tirana · Active");
    expect(studioSearches).toEqual([{ search: "tinta", sort: "name", page: 1, pageSize: 5 }]);
    expect(asked).toEqual([]);

    await userEvent.keyboard("{Enter}");
    await waitFor(() => expect(screen.getByTestId("where")).toHaveTextContent("/platform/studios/st-1"));
  });

  it("its hint names what an admin's search finds", async () => {
    renderShell(Role.Admin, "platform");
    await userEvent.click(screen.getByRole("button", { name: /^Search/ }));

    expect(await screen.findByText("Type at least 2 characters to find studios, pages and help articles.")).toBeInTheDocument();
  });
});

describe("QuickSearch: See all", () => {
  const seeAllClients = () => screen.findByRole("option", { name: "See all 12 clients" });

  it("a group with more than five matches ends with a See all row that names the real total", async () => {
    renderShell();
    await openAndType("kola");

    const row = await seeAllClients();
    const rows = within(group("Clients")).getAllByRole("option");
    // Five results, then the row: it is an option of the same group, so the same keys and the same reading order.
    expect(rows).toHaveLength(6);
    expect(rows.at(-1)).toBe(row);
    expect(row).toHaveAccessibleName("See all 12 clients");
  });

  it("there is no row while the group shows every match: five of five, or two of two", async () => {
    server.use(http.get(`${API}/search`, () => HttpResponse.json({ ...KOLA, clientTotal: 5 })));
    renderShell();
    await openAndType("kola");
    await screen.findByRole("group", { name: "Clients" });

    expect(within(group("Clients")).getAllByRole("option")).toHaveLength(5);
    expect(screen.queryByRole("option", { name: /^See all/ })).toBeNull();
  });

  it("an API from before the total existed gives no row rather than a guessed number", async () => {
    server.use(http.get(`${API}/search`, () => HttpResponse.json({ clients: KOLA.clients, appointments: [] })));
    renderShell();
    await openAndType("kola");
    await screen.findByRole("group", { name: "Clients" });

    expect(screen.queryByRole("option", { name: /^See all/ })).toBeNull();
  });

  it("upcoming appointments and pages never have one: no list can be filtered by the text", async () => {
    renderShell();
    await openAndType("kola");
    await seeAllClients();

    const appointments = within(group("Upcoming appointments")).getAllByRole("option");
    expect(appointments).toHaveLength(5);
    expect(appointments.map((o) => o.textContent).join(" ")).not.toMatch(/See all/);
    expect(screen.getAllByRole("option", { name: /^See all/ })).toHaveLength(1);
  });

  it("the arrows reach it after the group's last result, and Enter opens the client list with the text handed over", async () => {
    renderShell();
    await openAndType("kola");
    await seeAllClients();
    const input = await box();
    const selected = () => screen.getByRole("option", { selected: true });

    await userEvent.keyboard("{ArrowDown}{ArrowDown}{ArrowDown}{ArrowDown}");
    expect(selected()).toHaveTextContent("Lea Kola");
    await userEvent.keyboard("{ArrowDown}");
    expect(selected()).toHaveAccessibleName("See all 12 clients");
    expect(input).toHaveAttribute("aria-activedescendant", selected().id);
    expect(input).toHaveFocus();
    // The next key goes on into the next group, as from any other row.
    await userEvent.keyboard("{ArrowDown}");
    expect(within(group("Upcoming appointments")).getAllByRole("option")[0]).toHaveAttribute("aria-selected", "true");

    await userEvent.keyboard("{ArrowUp}{Enter}");

    await waitFor(() => expect(screen.getByTestId("where")).toHaveTextContent("/clients"));
    expect(screen.queryByRole("combobox")).toBeNull();
    expect(screen.getByTestId("handed")).toHaveTextContent("kola");
  });

  it("the searched text, which can be a person's name, never reaches the address", async () => {
    renderShell();
    await openAndType("kola");

    await userEvent.click(await seeAllClients());

    await waitFor(() => expect(screen.getByTestId("handed")).toHaveTextContent("kola"));
    expect(screen.getByTestId("url").textContent).toBe("/clients");
  });

  it("the status says how many results there are and which group holds more than it shows", async () => {
    renderShell();
    await openAndType("kola");
    await seeAllClients();

    // Ten results (five clients, five appointments): the See all row is not counted as one.
    expect(screen.getByRole("status")).toHaveTextContent("10 results. Showing 5 of 12 clients.");
  });

  it("someone whose menu has no Clients page is not offered the client list", async () => {
    renderShell(Role.Artist, "studio", SECTIONS_WITHOUT_CLIENTS);
    await openAndType("kola");
    await screen.findByRole("group", { name: "Clients" });

    expect(within(group("Clients")).getAllByRole("option")).toHaveLength(5);
    expect(screen.queryByRole("option", { name: /^See all/ })).toBeNull();
  });

  it("an artist with Clients in the menu gets the same row as an owner", async () => {
    renderShell(Role.Artist);
    await openAndType("kola");

    expect(await seeAllClients()).toBeInTheDocument();
  });

  it("help articles: See all opens Help's own search for the same text", async () => {
    const total = searchHelp("client", HELP_ARTICLES.filter((a) => a.roles.includes(Role.Owner)), []).length;
    expect(total).toBeGreaterThan(5);
    const opened = vi.fn();
    const listener = (e: Event) => opened((e as CustomEvent<string>).detail);
    window.addEventListener(OPEN_HELP_SEARCH_EVENT, listener);
    renderShell();
    await openAndType("client");

    const help = await screen.findByRole("group", { name: "Help articles" });
    const rows = within(help).getAllByRole("option");
    expect(rows).toHaveLength(6);
    expect(rows.at(-1)).toHaveAccessibleName(`See all ${total} help articles`);
    await userEvent.click(rows.at(-1)!);

    expect(opened).toHaveBeenCalledWith("client");
    await waitFor(() => expect(screen.queryByRole("combobox")).toBeNull());
    expect(screen.getByTestId("where")).toHaveTextContent("/dashboard");
    window.removeEventListener(OPEN_HELP_SEARCH_EVENT, listener);
  });

  const twelveStudios = () => http.post(`${API}/platform/studios/search`, () => HttpResponse.json({
    items: Array.from({ length: 5 }, (_, i) => ({
      id: `st-${i}`, name: `Tinta ${i}`, slug: `tinta-${i}`, city: "Tirana", isActive: true, subscriptionStatus: "Active", planName: "Studio",
    })),
    totalCount: 12, unfilteredCount: 40, page: 1, pageSize: 5,
  }));

  it("platform admin: See all N studios opens the studio list with the text handed over, not in the address", async () => {
    server.use(twelveStudios());
    renderShell(Role.Admin, "platform", ADMIN_SECTIONS);
    await openAndType("tinta");

    const row = await screen.findByRole("option", { name: "See all 12 studios" });
    expect(within(group("Studios")).getAllByRole("option").at(-1)).toBe(row);
    await userEvent.click(row);

    await waitFor(() => expect(screen.getByTestId("handed")).toHaveTextContent("tinta"));
    expect(screen.getByTestId("url").textContent).toBe("/platform/studios");
  });

  it("platform admin: no row when five or fewer studios match", async () => {
    renderShell(Role.Admin, "platform", ADMIN_SECTIONS);
    await openAndType("tinta");
    await screen.findByRole("group", { name: "Studios" });

    // The default answer: one studio of one.
    expect(screen.queryByRole("option", { name: /studios$/ })).toBeNull();
  });

  it("platform admin: no row when the menu has no Studios page", async () => {
    server.use(twelveStudios());
    renderShell(Role.Admin, "platform", SECTIONS);
    await openAndType("tinta");
    await screen.findByRole("group", { name: "Studios" });

    expect(within(group("Studios")).getAllByRole("option")).toHaveLength(5);
    expect(screen.queryByRole("option", { name: /studios$/ })).toBeNull();
  });
});

// HELP-TEXT-ON-DEMAND (21 Dec 2026): the Help articles load when the box first gets focus. Each test here holds that
// load open, so what shows before the text arrives can be seen.
describe("QuickSearch: the Help text, loaded on demand", () => {
  let loads = 0;
  let release: () => void = () => undefined;
  let fail: () => void = () => undefined;

  beforeEach(() => {
    loads = 0;
    resetHelpContentForTests(() => {
      loads += 1;
      return new Promise((resolve, reject) => {
        release = () => resolve(helpText);
        fail = () => reject(new TypeError("Failed to fetch dynamically imported module"));
      });
    });
  });
  afterEach(() => resetHelpContentForTests());

  it("nothing is fetched until the box gets focus, then once", async () => {
    renderShell();
    expect(loads).toBe(0);

    await openAndType("qu");
    await userEvent.type(await box(), "ick");

    expect(loads).toBe(1);
  });

  it("a search typed before the text arrives says Searching…, never No matches, then finds the article", async () => {
    renderShell();
    await openAndType("quick search");

    // The server has answered (nothing), and the Help text is still on its way: that is not "no matches" yet.
    await waitFor(() => expect(asked).toContain("quick search"));
    await new Promise((resolve) => { setTimeout(resolve, 100); });
    expect(screen.getByText("Searching…")).toBeInTheDocument();
    expect(screen.queryByText(/No matches/)).toBeNull();
    expect(screen.getByRole("status")).toHaveTextContent("");

    act(() => release());

    const help = await screen.findByRole("group", { name: "Help articles" });
    expect(within(help).getAllByRole("option")[0]).toHaveTextContent("Find a client, appointment or page with quick search");
    expect(screen.queryByText("Searching…")).toBeNull();
  });

  it("a failed load says to reload, and clients and pages are still searched", async () => {
    renderShell();
    await openAndType("an");
    act(() => fail());

    expect(await screen.findByRole("alert")).toHaveTextContent("A new version of TattooOS is out. Reload to search help articles.");
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
    expect(await screen.findByRole("group", { name: "Clients" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Help articles" })).toBeNull();
    await waitFor(() => expect(screen.getByRole("status")).toHaveTextContent("Help articles couldn't be searched."));
  });
});
