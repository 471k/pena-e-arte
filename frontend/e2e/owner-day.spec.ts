import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { MS_ROLE_CLAIM, STUDIO_ID, mockApiFallback, loginAs } from "./helpers";

// REDESIGN-INK P3: the owner's day in a real browser. A mocked Wednesday at 14:20 in Tirana (the page's clock is set,
// so the needle and "In progress" are fixed), at 1440, 1024, 800, 390 and 320px, at 400 % zoom (320x256), in forced
// colours, and through axe. The light and dark projects give both schemes.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];

/** Today's date in Tirana, as YYYY-MM-DD, so the mocked day is the studio's today whenever this runs. */
function tiranaToday(): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "Europe/Tirane" }).format(new Date());
}
function tiranaOffset(date: string): string {
  // "GMT+1" or "GMT+2" for that day.
  const name = new Intl.DateTimeFormat("en-US", { timeZone: "Europe/Tirane", timeZoneName: "short" })
    .formatToParts(new Date(`${date}T12:00:00Z`)).find((p) => p.type === "timeZoneName")!.value;
  const h = Number(name.replace("GMT", "") || "0");
  return `+0${h}:00`;
}
const DAY = tiranaToday();
const OFFSET = tiranaOffset(DAY);
const at = (hhmm: string): string => new Date(`${DAY}T${hhmm}:00${OFFSET}`).toISOString();

/** A token that outlives the fixed clock whatever time of day this runs (the shared one lasts an hour of real time). */
function ownerToken(): string {
  const enc = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64");
  return `${enc({ alg: "HS256", typ: "JWT" })}.${enc({
    sub: "user-id-owner", email: "owner@tinta-alma.com", given_name: "owner", tenant_id: STUDIO_ID,
    [MS_ROLE_CLAIM]: "owner", exp: Math.floor(Date.now() / 1000) + 3 * 86_400,
  })}.fakesig`;
}

const ARTISTS = [["a1", "Ardit", "Hoxha"], ["a2", "Elira", "Kola"], ["a3", "Sara", "Meta"]].map(([id, firstName, lastName]) => ({
  id, studioId: STUDIO_ID, userId: null, firstName, lastName, email: `${id}@tinta-alma.com`, specializations: [],
  hourlyRate: null, isActive: true, avatarUrl: null, portfolioImages: [], slug: null,
  createdAt: "2026-01-01T00:00:00Z", updatedAt: "2026-01-01T00:00:00Z",
}));

let n = 0;
function appt(artistId: string | null, client: string, from: string, to: string, status: string, serviceName: string | null = null) {
  n += 1;
  return {
    id: `appt-${n}`, studioId: STUDIO_ID, artistId, clientId: `c-${n}`, date: at(from), endDate: at(to), durationMinutes: 60,
    status, depositStatus: "Paid", depositAmount: 0, notes: null, createdAt: at("08:00"), clientName: client, serviceName,
  };
}

// Sample people, not real ones.
const DAY_APPTS = [
  appt("a1", "Genti B.", "10:30", "13:30", "Completed"),
  appt("a1", "Ana L.", "14:00", "18:00", "Confirmed", "Blackwork sleeve, session 2"),
  appt("a1", "Rei K.", "18:30", "19:30", "Cancelled"),
  appt("a2", "Drini", "11:00", "12:00", "Completed"),
  appt("a2", "Klea T.", "13:00", "16:00", "Confirmed", "Fineline botanical"),
  appt("a2", "Mira S.", "17:00", "19:00", "Pending"),
  appt("a3", "Edi P.", "10:00", "11:30", "NoShow"),
  appt("a3", "Besa R.", "12:00", "14:00", "Completed"),
  appt("a3", "Olti K.", "15:30", "17:30", "Confirmed", "Geometric forearm"),
  appt("a3", "Ina D.", "18:00", "19:30", "Confirmed", "Cover-up"),
  appt(null, "Lorik D.", "16:00", "18:00", "Pending", "Japanese half sleeve"),
];

const EXCEPTIONS = {
  generatedAt: at("14:20"), windowDays: 7, maxItemsPerGroup: 10,
  groups: [
    { kind: "Unassigned", total: 1, items: [{ appointmentId: "appt-11", appointmentDate: at("16:00"), clientName: "Lorik D.",
      artistName: null, appointmentStatus: "Pending", readiness: null, deposit: null }] },
    { kind: "UnpaidDeposit", total: 1, items: [{ appointmentId: "appt-x", appointmentDate: at("11:00"), clientName: "Dea P.",
      artistName: "Sara Meta", appointmentStatus: "Confirmed", readiness: null, deposit: { amount: 5000, currency: "ALL", payment: null } }] },
  ],
};

async function openOwnerDay(page: Page, width: number, height: number = 900): Promise<void> {
  await page.clock.install({ time: new Date(at("14:20")) });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width, height });
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) =>
    route.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "ALL", countryCode: "AL" })));
  await page.route("**/api/v1/artists", (route) => route.fulfill(json(ARTISTS)));
  await page.route("**/api/v1/artists?*", (route) => route.fulfill(json(ARTISTS)));
  await page.route("**/api/v1/appointments?*", (route) => route.fulfill(json(DAY_APPTS)));
  await page.route("**/api/v1/dashboard/exceptions", (route) => route.fulfill(json(EXCEPTIONS)));
  await loginAs(page, ownerToken(), "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/dashboard");
  await expect(page.getByTestId("day-summary")).toHaveText("9 appointments today, 2 not confirmed yet");
}

/**
 * A block's accessible name, "<client>, <detail>, <status>". Chrome sets a space before each comma (the screen-reader-only
 * comma is its own box), which a screen reader reads the same; jsdom's unit tests pin the exact string.
 */
function named(...parts: string[]): RegExp {
  return new RegExp(`^${parts.map((p) => p.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")).join("\\s*,\\s*")}$`);
}

async function sideways(page: Page): Promise<number> {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

async function violations(page: Page): Promise<string[]> {
  const results = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  return results.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`);
}

test("owner day: the timeline from 800px, the list below, the needle at 14:20, nothing sideways at 1440/1024/800/390/320", async ({ page }) => {
  await openOwnerDay(page, 1440);
  const timeline = page.getByTestId("day-timeline");
  const list = page.getByTestId("day-list");

  for (const width of [1440, 1024, 800]) {
    await page.setViewportSize({ width, height: 900 });
    await expect(timeline).toBeVisible();
    await expect(list).toBeHidden();
    await expect(timeline.getByTestId("timeline-needle")).toContainText("14:20");
    await expect(timeline.getByRole("heading", { level: 3 })).toHaveText(["Ardit Hoxha", "Elira Kola", "Sara Meta", "No artist yet"]);
    expect(await sideways(page), `the page scrolls sideways at ${width}px`).toBeLessThanOrEqual(0);
  }
  // The needle is on 14:20: a third of the way between the 14:00 and 16:00 labels... measured against the scale.
  const needleX = await timeline.getByTestId("timeline-needle").evaluate((el) => el.getBoundingClientRect().left);
  const label14 = await timeline.getByText("14:00", { exact: true }).evaluate((el) => { const r = el.getBoundingClientRect(); return r.left + r.width / 2; });
  const label16 = await timeline.getByText("16:00", { exact: true }).evaluate((el) => { const r = el.getBoundingClientRect(); return r.left + r.width / 2; });
  expect(Math.abs(needleX - (label14 + (label16 - label14) / 6))).toBeLessThan(2);

  for (const width of [390, 320]) {
    await page.setViewportSize({ width, height: 844 });
    await expect(list).toBeVisible();
    await expect(timeline).toBeHidden();
    await expect(list.getByTestId("day-list-now")).toContainText("14:20");
    await expect(list.getByRole("link", { name: named("Ana L.", "Blackwork sleeve, session 2", "Confirmed", "In progress") })).toBeVisible();
    expect(await sideways(page), `the page scrolls sideways at ${width}px`).toBeLessThanOrEqual(0);
    const book = await page.getByRole("button", { name: "Book an appointment", exact: true }).boundingBox();
    expect(book!.x + book!.width).toBeLessThanOrEqual(width);
    expect(book!.height).toBeGreaterThanOrEqual(44);
  }
});

test("owner day at 400 % (320x256): the list, the week and what needs you reflow with no sideways scroll", async ({ page }) => {
  await openOwnerDay(page, 320, 256);
  await expect(page.getByTestId("day-list")).toBeVisible();
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  // Every action in "Needs you" is a 44px target.
  for (const action of await page.getByTestId("owner-exceptions").getByRole("link").all()) {
    const box = await action.boundingBox();
    expect(box!.height).toBeGreaterThanOrEqual(44);
  }
  await page.getByTestId("this-week").scrollIntoViewIfNeeded();
  expect(await sideways(page)).toBeLessThanOrEqual(0);
});

test("owner day: the dotwork follows the scheme, and in forced colours it goes while every word stays", async ({ page }, testInfo) => {
  await openOwnerDay(page, 1440);
  const completed = page.getByTestId("day-timeline").getByRole("link", { name: named("Genti B.", "Completed") });
  const ink = testInfo.project.name.includes("dark") ? "dotwork-ivory" : "dotwork-ink";
  expect(await completed.evaluate((el) => getComputedStyle(el).backgroundImage)).toContain(ink);

  await page.emulateMedia({ forcedColors: "active" });
  expect(await completed.evaluate((el) => getComputedStyle(el).backgroundImage)).toBe("none");
  for (const word of ["Completed", "Confirmed", "Cancelled", "No show", "Requested"]) {
    await expect(page.getByTestId("day-timeline").getByText(word, { exact: true }).first()).toBeVisible();
  }
  // Outlines stay drawn: the shape still says the status.
  expect(await completed.evaluate((el) => getComputedStyle(el).borderTopStyle)).toBe("solid");
  const requested = page.getByTestId("day-timeline").getByRole("link", { name: named("Mira S.", "Requested") });
  expect(await requested.evaluate((el) => getComputedStyle(el).borderTopStyle)).toBe("dashed");
});

test("owner day has no WCAG 2.2 AA violations at 1440 and at 390", async ({ page }) => {
  await openOwnerDay(page, 1440);
  expect(await violations(page)).toEqual([]);
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByTestId("day-list")).toBeVisible();
  expect(await violations(page)).toEqual([]);
});

test("owner day: the now-line runs behind the session in progress, and the phone list has its now row instead (RELAND R5)", async ({ page }, testInfo) => {
  await openOwnerDay(page, 1440);
  const timeline = page.getByTestId("day-timeline");
  // Ana L., Confirmed 14:00–18:00, is in progress at 14:20 on Ardit Hoxha's lane.
  const block = timeline.locator('[data-testid="timeline-block"][data-status="Confirmed"]')
    .filter({ has: page.getByRole("link", { name: named("Ana L.", "Blackwork sleeve, session 2", "Confirmed") }) });
  await expect(block).toHaveCount(1);
  const line = timeline.locator('[data-testid="timeline-needle"] > span').first();
  const lineBox = (await line.boundingBox())!;
  const blockBox = (await block.boundingBox())!;
  const x = lineBox.x + lineBox.width / 2;
  const y = blockBox.y + blockBox.height / 2;
  expect(x).toBeGreaterThan(blockBox.x);
  expect(x).toBeLessThan(blockBox.x + blockBox.width);
  // What's on top where the line crosses the block is the block: the line is behind it. The needle is
  // pointer-events: none, which elementFromPoint skips, so the probe makes it hit-testable for the one reading;
  // otherwise this would pass with the line painted over the block too.
  const hitIsBlock: boolean = await block.evaluate((el, [px, py]) => {
    const needle = document.querySelector<HTMLElement>('[data-testid="timeline-needle"]')!;
    needle.style.pointerEvents = "auto";
    const hit = document.elementFromPoint(px, py);
    needle.style.pointerEvents = "";
    return hit?.closest('[data-testid="timeline-block"]') === el;
  }, [x, y]);
  expect(hitIsBlock, "the now-line paints over the session in progress").toBe(true);
  await page.screenshot({ path: testInfo.outputPath("p3-needle-1440.png") });

  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByTestId("timeline-needle")).toBeHidden();
  await expect(page.getByTestId("day-list").getByTestId("day-list-now")).toBeVisible();
});
