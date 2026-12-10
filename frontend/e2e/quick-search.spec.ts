import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { CLIENT_ID, APPT_ID, OWNER_TOKEN, mockApiFallback, mockStudioZone, loginAs } from "./helpers";

// PB4: the staff quick search (Ctrl K) in a real browser. jsdom can't show what matters most here: that focus
// really stays in the box while the arrows move the highlight, that a real Radix dialog gives focus back, that
// the open search passes axe, and that on a phone the Search row is in the navigation drawer.

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"];

async function signInAsOwner(page: Page) {
  await mockApiFallback(page);
  await mockStudioZone(page);
  await page.route("**/api/v1/search*", async (route) => {
    const q = new URL(route.request().url()).searchParams.get("q") ?? "";
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify(q.toLowerCase().startsWith("an")
        ? {
            clients: [
              { id: CLIENT_ID, name: "Ana Kola", phoneLast4: "4567", maskedEmail: "a•••@example.com" },
              { id: "c2c2c2c2-c2c2-c2c2-c2c2-c2c2c2c2c2c2", name: "Anabela Costa", phoneLast4: null, maskedEmail: "b•••@example.com" },
            ],
            appointments: [{ id: APPT_ID, clientName: "Ana Kola", date: "2026-12-10T13:00:00Z", serviceName: "Linework" }],
          }
        : { clients: [], appointments: [] }),
    });
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard/i);
}

test("owner, keyboard only: Ctrl K opens the search, the arrows move the highlight, Enter opens the client", async ({ page }) => {
  await signInAsOwner(page);
  // The shortcut belongs to the staff layout: wait for it to be on screen, or the key is pressed at the sign-in
  // redirect, before anything is listening.
  await expect(page.getByRole("complementary", { name: "Sidebar" }).getByRole("button", { name: /^Search/ })).toBeVisible();

  await page.keyboard.press("Control+k");
  const box = page.getByRole("combobox");
  await expect(box).toBeFocused();

  await page.keyboard.type("ana");
  const clients = page.getByRole("group", { name: "Clients" });
  await expect(clients.getByRole("option")).toHaveCount(2);
  await expect(page.getByRole("group", { name: "Upcoming appointments" }).getByRole("option")).toContainText("14:00");

  // The first result is highlighted without a key press, and focus never leaves the box.
  await expect(page.getByRole("option", { selected: true })).toContainText("Ana Kola");
  await page.keyboard.press("ArrowDown");
  await expect(page.getByRole("option", { selected: true })).toContainText("Anabela Costa");
  await expect(box).toBeFocused();
  await expect(box).toHaveAttribute("aria-activedescendant", (await page.getByRole("option", { selected: true }).getAttribute("id"))!);

  await page.keyboard.press("ArrowUp");
  await page.keyboard.press("Enter");

  await expect(page).toHaveURL(new RegExp(`/clients/${CLIENT_ID}$`));
  // The search is gone: asked of the search itself, not of "any combobox". The client page an owner lands on has
  // a combobox of its own (the "Assigned artist" select), so "no combobox on the page" was true only while that
  // page was still loading, and failed whenever the page settled before the check (1 run in 20, 8 Dec 2026).
  await expect(page.getByRole("dialog", { name: "Search" })).toHaveCount(0);
  await expect(page.getByRole("combobox", { name: /^Search / })).toHaveCount(0);
});

test("owner: the open search has no accessibility violations, and Esc gives focus back to the Search row", async ({ page }) => {
  await signInAsOwner(page);
  const row = page.getByRole("complementary", { name: "Sidebar" }).getByRole("button", { name: /^Search/ });

  await row.click();
  await page.getByRole("combobox").fill("ana");
  await expect(page.getByRole("group", { name: "Clients" })).toBeVisible();

  const results = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(WCAG_TAGS).analyze();
  expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)).toEqual([]);

  // Rows are at least 44px tall: they are tapped as often as clicked.
  const box = await page.getByRole("option").first().boundingBox();
  expect(box?.height ?? 0).toBeGreaterThanOrEqual(44);

  await page.keyboard.press("Escape");
  await expect(page.getByRole("combobox")).toHaveCount(0);
  await expect(row).toBeFocused();
});

test("owner at 390px: Search is the first row of the navigation drawer, and the header is as it was", async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await signInAsOwner(page);

  // The header keeps every control inline at 100% text (mobile-header.spec.ts): the search did not go there.
  const header = page.locator("header").first();
  await expect(header.getByRole("button", { name: /search/i })).toHaveCount(0);
  await expect(header.getByRole("button", { name: "Open help menu" })).toBeVisible();

  await page.getByRole("button", { name: "Open navigation menu" }).click();
  const drawer = page.getByRole("dialog");
  const row = drawer.getByRole("button", { name: "Search" });
  await expect(row).toBeVisible();
  expect((await row.boundingBox())?.height ?? 0).toBeGreaterThanOrEqual(44);

  await row.click();

  // The drawer closes and the search opens in its place, full width with a margin, nothing off-screen.
  const box = page.getByRole("combobox");
  await expect(box).toBeFocused();
  await expect(page.getByRole("navigation", { name: "Mobile navigation" })).toHaveCount(0);
  const dialog = await page.getByRole("dialog", { name: "Search" }).boundingBox();
  expect(dialog && dialog.x >= 0 && dialog.x + dialog.width <= 390).toBeTruthy();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true);

  // With the drawer gone, focus goes back to the button that opens the navigation.
  await page.keyboard.press("Escape");
  await expect(page.getByRole("button", { name: "Open navigation menu" })).toBeFocused();
});

test("owner, keyboard only: more than five clients match, so the group ends with See all; Enter opens the client list on that search", async ({ page }) => {
  await signInAsOwner(page);
  // Twelve clients called Kola, of whom the search shows five. Registered after signInAsOwner's own search route,
  // so this one answers (Playwright runs the most recently registered matching route first).
  const kolas = ["Ana", "Besa", "Dea", "Era", "Lea", "Mira", "Nora", "Olta", "Rea", "Sara", "Teuta", "Vera"].map((firstName, i) => ({
    id: `c0c0c0c0-0000-0000-0000-${String(i).padStart(12, "0")}`,
    studioId: "s-1", firstName, lastName: "Kola", email: `${firstName.toLowerCase()}@example.com`, phone: null,
    createdAt: "2026-01-10T09:00:00Z", userId: null, artistId: null, artistName: null, erasureRequestedAt: null, archivedAt: null,
  }));
  await page.route("**/api/v1/search*", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({
        clients: kolas.slice(0, 5).map((c) => ({ id: c.id, name: `${c.firstName} Kola`, phoneLast4: null, maskedEmail: `${c.firstName[0].toLowerCase()}•••@example.com` })),
        appointments: [],
        clientTotal: kolas.length,
      }),
    });
  });
  const listSearches: Array<string | null> = [];
  // The list itself, with or without a query string (never /clients/<id>).
  await page.route(/\/api\/v1\/clients(\?.*)?$/, async (route) => {
    const search = new URL(route.request().url()).searchParams.get("search");
    listSearches.push(search);
    await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(search === "kola" ? kolas : []) });
  });
  await expect(page.getByRole("complementary", { name: "Sidebar" }).getByRole("button", { name: /^Search/ })).toBeVisible();

  await page.keyboard.press("Control+k");
  const box = page.getByRole("combobox");
  await expect(box).toBeFocused();
  await page.keyboard.type("kola");

  // The row is the group's sixth option, named with the real total, and as tall as a result.
  const clients = page.getByRole("group", { name: "Clients" });
  const seeAll = page.getByRole("option", { name: "See all 12 clients" });
  await expect(clients.getByRole("option")).toHaveCount(6);
  await expect(clients.getByRole("option").last()).toHaveText("See all 12 clients");
  expect((await seeAll.boundingBox())?.height ?? 0).toBeGreaterThanOrEqual(44);
  await expect(page.getByRole("status")).toHaveText(/Showing 5 of 12 clients\./);

  // With the row on screen the open search still passes axe (its text colour, its role inside the group).
  const results = await new AxeBuilder({ page }).include('[role="dialog"]').withTags(WCAG_TAGS).analyze();
  expect(results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)).toEqual([]);

  // Five presses from the first result land on it; focus never leaves the box.
  for (let i = 0; i < 5; i++) await page.keyboard.press("ArrowDown");
  await expect(seeAll).toHaveAttribute("aria-selected", "true");
  await expect(box).toBeFocused();
  await expect(box).toHaveAttribute("aria-activedescendant", (await seeAll.getAttribute("id"))!);

  // From here on, every request for the client list is the list page's own.
  listSearches.length = 0;
  await page.keyboard.press("Enter");

  // The client list, already searched for the same text and showing the twelve the row promised. The text is a
  // person's name: it is in the page's search box and in no part of the address.
  await expect(page).toHaveURL(/\/clients$/);
  // The search is gone: asked of the search itself, not of "any combobox". The client list has comboboxes of its
  // own (its filters), so "no combobox on the page" would hold only while the list was still loading.
  await expect(page.getByRole("dialog", { name: "Search" })).toHaveCount(0);
  await expect(page.getByRole("combobox", { name: /^Search / })).toHaveCount(0);
  await expect(page.getByLabel("Search clients by name, email or phone")).toHaveValue("kola");
  await expect(page.getByText("12 clients", { exact: true })).toBeVisible();
  expect(page.url()).not.toContain("kola");
  // The list never loaded unfiltered first: every request it made carried the text.
  expect(listSearches.length).toBeGreaterThan(0);
  expect(listSearches.every((s) => s === "kola")).toBe(true);
});
