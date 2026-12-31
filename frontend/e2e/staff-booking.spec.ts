import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { MS_ROLE_CLAIM, STUDIO_ID, answerOutsideRequests, mockApiFallback, loginAs } from "./helpers";

// STAFF-BOOKING: an owner or an artist books for a client. The whole way once in a real browser (someone calls, isn't a
// client yet, gets a time and stands in the Schedule), every way in on a phone and on a desktop, and the layout. The
// page's clock is a Wednesday, 10 March 2027, 14:20 in Tirana, so the week and the open times are fixed.

const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const NOW = new Date("2027-03-10T13:20:00Z");
const TOMORROW_10 = "2027-03-11T09:00:00Z";
const LUNA_ID = "a1a1a1a1-0000-4000-8000-000000000001";
const ANA_ID = "c1c1c1c1-0000-4000-8000-000000000001";
const ERA_ID = "c1c1c1c1-0000-4000-8000-000000000002";
const NEW_APPT = "d1d1d1d1-0000-4000-8000-000000000001";

function token(role: "owner" | "artist"): string {
  const enc = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64");
  return `${enc({ alg: "HS256", typ: "JWT" })}.${enc({
    sub: `user-id-${role}`, email: `${role}@tinta-alma.com`, given_name: role, tenant_id: STUDIO_ID,
    [MS_ROLE_CLAIM]: role, exp: Math.floor(NOW.getTime() / 1000) + 3 * 86_400,
  })}.fakesig`;
}

// Sample people, not real ones.
const ARTISTS = [[LUNA_ID, "Luna", "Artista"], ["a1a1a1a1-0000-4000-8000-000000000002", "Ardit", "Hoxha"]].map(([id, firstName, lastName], i) => ({
  id, studioId: STUDIO_ID, userId: i === 0 ? "user-id-artist" : null, firstName, lastName, email: `${firstName.toLowerCase()}@tinta-alma.com`,
  specializations: [], hourlyRate: null, isActive: true, avatarUrl: null, portfolioImages: [], slug: null,
  createdAt: "2026-01-01T00:00:00Z", updatedAt: "2026-01-01T00:00:00Z",
}));
const ANA = {
  id: ANA_ID, studioId: STUDIO_ID, firstName: "Ana", lastName: "Hoxha-Përmeti", email: "ana@example.com", phone: "+355690000001",
  createdAt: "2026-01-10T09:00:00Z", userId: null, artistId: null, artistName: null, erasureRequestedAt: null, archivedAt: null,
};

interface Sent { bookings: Record<string, unknown>[]; }

async function signIn(page: Page, role: "owner" | "artist", width: number): Promise<Sent> {
  const sent: Sent = { bookings: [] };
  const clients = [ANA];
  let booked: Record<string, unknown> | null = null;
  await page.clock.install({ time: NOW });
  await page.setViewportSize({ width, height: 844 });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({
    id: STUDIO_ID, name: "Tinta & Alma", city: "Tirana", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL",
  })));
  await page.route(/\/api\/v1\/artists(\?.*)?$/, (r) => r.fulfill(json(ARTISTS)));
  await page.route("**/api/v1/artists/me", (r) => r.fulfill(json(ARTISTS[0])));
  await page.route("**/api/v1/artists/*/schedule", (r) => r.fulfill(json({
    artistId: LUNA_ID, blockedDates: [],
    schedule: [0, 1, 2, 3, 4, 5, 6].map((dayOfWeek) => ({ dayOfWeek, startTime: "09:00:00", endTime: "18:00:00", isAvailable: true })),
  })));
  await page.route(/\/api\/v1\/clients(\?.*)?$/, (r) => {
    if (r.request().method() === "POST") {
      const created = { ...ANA, ...(r.request().postDataJSON() as object), id: ERA_ID, createdAt: NOW.toISOString() };
      clients.push(created);
      return r.fulfill(json(created, 201));
    }
    const search = (new URL(r.request().url()).searchParams.get("search") ?? "").toLowerCase();
    return r.fulfill(json(clients.filter((c) => `${c.firstName} ${c.lastName} ${c.email}`.toLowerCase().includes(search))));
  });
  await page.route(/\/api\/v1\/clients\/c1c1c1c1-[^/]+$/, (r) => r.fulfill(json(clients.find((c) => r.request().url().endsWith(c.id)) ?? ANA)));
  await page.route("**/api/v1/search*", (r) => r.fulfill(json({ clients: [], appointments: [], clientTotal: 0 })));
  await page.route("**/api/v1/clients/*/profile", (r) => r.fulfill(json(null)));
  await page.route("**/api/v1/clients/*/portable-profile", (r) => r.fulfill(json(null)));
  await page.route("**/api/v1/appointments/booking-confirmation", (r) => r.fulfill(json({ emailsClient: true })));
  await page.route("**/api/v1/appointments/available-slots**", (r) => {
    const from = new URL(r.request().url()).searchParams.get("from");
    return r.fulfill(json({
      from, to: "2027-03-16", durationMinutes: 60, stepMinutes: 60, nextAvailable: TOMORROW_10,
      days: from === "2027-03-10" ? [{ date: "2027-03-11", starts: [TOMORROW_10, "2027-03-11T10:00:00Z", "2027-03-11T13:00:00Z"] }] : [],
    }));
  });
  await page.route("**/api/v1/appointments/check-slot**", (r) => r.fulfill(json({ available: true, reason: null })));
  await page.route(/\/api\/v1\/appointments(\?.*)?$/, (r) => {
    if (r.request().method() !== "POST") return r.fulfill(json(booked ? [booked] : []));
    const body = r.request().postDataJSON() as Record<string, unknown>;
    sent.bookings.push(body);
    const start = new Date(String(body.date));
    const who = clients.find((c) => c.id === body.clientId)!;
    booked = {
      id: NEW_APPT, studioId: STUDIO_ID, artistId: body.artistId, clientId: body.clientId, date: body.date,
      endDate: new Date(start.getTime() + Number(body.durationMinutes) * 60_000).toISOString(), durationMinutes: body.durationMinutes,
      status: "Confirmed", depositStatus: "Pending", depositAmount: 0, notes: body.notes, createdAt: NOW.toISOString(),
      clientName: `${who.firstName} ${who.lastName}`, artistName: "Luna Artista", serviceName: null, tattooDescription: body.tattooDescription,
      attachments: [], desiredPlacementLocations: [],
    };
    return r.fulfill(json(booked, 201));
  });
  await page.route(`**/api/v1/appointments/${NEW_APPT}`, (r) => r.fulfill(json(booked)));
  await page.route("**/api/v1/dashboard/exceptions", (r) => r.fulfill(json({ generatedAt: NOW.toISOString(), windowDays: 7, maxItemsPerGroup: 10, groups: [] })));
  await loginAs(page, token(role), `${role}@tinta-alma.com`, /^(?!.*\/login).+/);
  return sent;
}

/** To another page without loading the app again. */
async function go(page: Page, path: string): Promise<void> {
  await page.evaluate((to) => {
    history.pushState({}, "", to);
    dispatchEvent(new PopStateEvent("popstate", { state: {} }));
  }, path);
}

const heading = (page: Page) => page.getByRole("heading", { level: 1, name: "New appointment" });
const client = (page: Page) => page.getByRole("main").getByRole("combobox", { name: /^Client/ });

async function sideways(page: Page): Promise<number> {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  return results.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`);
}

test("someone calls: a new client, an open time, booked, and in the Schedule", async ({ page }) => {
  const sent = await signIn(page, "owner", 1280);
  await go(page, "/schedule");
  await page.getByRole("button", { name: "New appointment" }).click();
  await expect(heading(page)).toBeVisible();

  // Nobody by that name yet.
  await client(page).fill("Era");
  await expect(page.getByText(/Nobody found for "Era"/)).toBeVisible();
  await page.getByRole("button", { name: "New client" }).click();
  const dialog = page.getByRole("dialog", { name: "New client" });
  await dialog.getByLabel("First name").fill("Era");
  await dialog.getByLabel("Last name").fill("Nova");
  await dialog.getByLabel("Email").fill("era@example.com");
  await dialog.getByRole("combobox", { name: "Select artist" }).click();
  await page.getByRole("option", { name: "Luna Artista" }).click();
  await dialog.getByRole("button", { name: "Create Client" }).click();
  await expect(dialog).toBeHidden();
  await expect(client(page)).toHaveValue("Era Nova");

  await page.getByRole("combobox", { name: /^Artist/ }).click();
  await page.getByRole("option", { name: "Luna Artista" }).click();
  await page.getByRole("button", { name: "10:00" }).click();
  await expect(page.getByLabel(/^Date and time/)).toHaveValue("2027-03-11T10:00");
  await page.getByLabel(/What's it for/).fill("A swallow on the wrist");
  await expect(page.getByTestId("staff-booking-review")).toContainText("Thu, 11 Mar 2027");
  await expect(page.getByTestId("who-is-told")).toHaveText("Era gets an email with the time.");
  await page.getByRole("button", { name: "Book appointment" }).click();

  await expect(page).toHaveURL(new RegExp(`/appointments/${NEW_APPT}$`));
  await expect(page.getByText("Booked. Era gets an email.")).toBeVisible();
  expect(sent.bookings).toHaveLength(1);
  expect(sent.bookings[0]).toMatchObject({ clientId: ERA_ID, artistId: LUNA_ID, date: "2027-03-11T09:00:00.000Z", durationMinutes: 60 });

  await go(page, "/schedule");
  await expect(page.getByRole("main").getByText("Era Nova").first()).toBeVisible();
});

test("the open list of clients never blocks the button under it: one click books or names what's missing", async ({ page }) => {
  await signIn(page, "owner", 390);
  await go(page, "/appointments/new");
  await client(page).click();
  await expect(page.getByRole("option", { name: /Ana Hoxha/ })).toBeVisible();
  await page.getByRole("button", { name: "Book appointment" }).click();
  await expect(page.getByRole("alert", { name: "There are 4 things to fix" })).toBeFocused();
  // Each line goes to its field.
  await page.getByRole("link", { name: /Choose a client from the list/ }).click();
  await expect(client(page)).toBeFocused();
});

for (const width of [390, 1280]) {
  test(`the owner's ways in at ${width}px, each with what it knows`, async ({ page }) => {
    await signIn(page, "owner", width);
    await go(page, "/dashboard");
    const buttons = page.getByRole("button", { name: "Book an appointment", exact: true });
    await expect(page.getByTestId("day-empty")).toBeVisible();
    await expect(buttons).toHaveCount(2);
    for (const which of [0, 1]) {
      await buttons.nth(which).click();
      await expect(heading(page)).toBeVisible();
      await expect(client(page)).toHaveValue("");
      await page.goBack();
      await expect(page.getByTestId("day-empty")).toBeVisible();
    }

    // Next week, with an artist chosen: both come along.
    await go(page, `/schedule?artistId=${LUNA_ID}`);
    await page.getByRole("button", { name: /next week/i }).click();
    await page.getByRole("button", { name: "New appointment" }).click();
    await expect(page).toHaveURL(/date=2027-03-15/);
    await expect(page.getByTestId("staff-booking-review")).toContainText("Luna Artista");

    await go(page, `/clients/${ANA_ID}`);
    await page.getByRole("button", { name: "Book", exact: true }).click();
    await expect(client(page)).toHaveValue("Ana Hoxha-Përmeti");

    await page.keyboard.press("Control+k");
    await page.keyboard.type("new app");
    await page.getByRole("option", { name: /New appointment/ }).click();
    await expect(page).toHaveURL(/\/appointments\/new$/);
    await expect(client(page)).toHaveValue("");
  });

  test(`an artist's way in from Today at ${width}px books with themselves`, async ({ page }) => {
    await signIn(page, "artist", width);
    await go(page, "/today");
    await page.getByRole("button", { name: "New appointment" }).click();
    await expect(heading(page)).toBeVisible();
    await expect(page.getByRole("main").getByText("With you")).toBeVisible();
    await expect(page.getByRole("combobox", { name: /^Artist/ })).toHaveCount(0);
  });
}

test("the form fits at 320px, at 390px, on a desktop and with 200% text", async ({ page }) => {
  await signIn(page, "owner", 320);
  await go(page, `/appointments/new?client=${ANA_ID}&artist=${LUNA_ID}`);
  await expect(client(page)).toHaveValue("Ana Hoxha-Përmeti");
  await expect(page.getByRole("button", { name: "10:00" })).toBeVisible();
  for (const width of [320, 390, 768, 1280]) {
    await page.setViewportSize({ width, height: 844 });
    expect(await sideways(page), `sideways at ${width}px`).toBeLessThanOrEqual(0);
  }
  await page.addStyleTag({ content: "html { font-size: 200% !important; }" });
  for (const width of [320, 390]) {
    await page.setViewportSize({ width, height: 844 });
    expect(await sideways(page), `sideways at ${width}px with 200% text`).toBeLessThanOrEqual(0);
  }
  const box = await page.getByRole("button", { name: "Book appointment" }).boundingBox();
  expect(box!.x).toBeGreaterThanOrEqual(0);
  expect(box!.x + box!.width).toBeLessThanOrEqual(390);
});

test("the Schedule's header and a client's header hold the new button at 320, 390 and 768px", async ({ page }) => {
  await signIn(page, "owner", 320);
  for (const [path, name] of [["/schedule", "New appointment"], [`/clients/${ANA_ID}`, "Book"]] as const) {
    await go(page, path);
    const button = page.getByRole("button", { name, exact: true });
    for (const width of [320, 390, 768]) {
      await page.setViewportSize({ width, height: 844 });
      await expect(button).toBeVisible();
      const box = await button.boundingBox();
      expect(box!.x + box!.width, `${name} at ${width}px`).toBeLessThanOrEqual(width);
      expect(await sideways(page), `${path} sideways at ${width}px`).toBeLessThanOrEqual(0);
    }
  }
});

test("no WCAG 2.2 AA violations: empty, with the list open, with errors, and in the dialog", async ({ page }) => {
  await signIn(page, "owner", 390);
  await go(page, "/appointments/new");
  await expect(client(page)).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await page.getByRole("button", { name: "Book appointment" }).click();
  await client(page).click();
  await expect(page.getByRole("option", { name: /Ana Hoxha/ })).toBeVisible();
  expect(await violations(page)).toEqual([]);
  await page.keyboard.press("Escape");
  await page.getByRole("button", { name: "New client" }).click();
  await expect(page.getByRole("dialog", { name: "New client" })).toBeVisible();
  expect(await violations(page)).toEqual([]);
});
