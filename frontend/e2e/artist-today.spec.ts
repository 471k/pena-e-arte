import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { MS_ROLE_CLAIM, STUDIO_ID, mockApiFallback, loginAs } from "./helpers";

// REDESIGN-INK P4: the artist's Today in a real browser. A mocked day with the page clock at 14:20 in Tirana: one
// session finished, one in progress (the main card, on paper), one requested later. At 390 and 320px, at 400 % zoom
// (320x256), at 1280 (the column is at most 48rem, centred), and through axe; the light and dark projects give both
// schemes, and the paper card stays paper in both.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];

function tiranaToday(): string {
  return new Intl.DateTimeFormat("en-CA", { timeZone: "Europe/Tirane" }).format(new Date());
}
function tiranaOffset(date: string): string {
  const name = new Intl.DateTimeFormat("en-US", { timeZone: "Europe/Tirane", timeZoneName: "short" })
    .formatToParts(new Date(`${date}T12:00:00Z`)).find((p) => p.type === "timeZoneName")!.value;
  return `+0${Number(name.replace("GMT", "") || "0")}:00`;
}
const DAY = tiranaToday();
const OFFSET = tiranaOffset(DAY);
const at = (hhmm: string): string => new Date(`${DAY}T${hhmm}:00${OFFSET}`).toISOString();

/** A token that outlives the fixed clock whatever time of day this runs. */
function artistToken(): string {
  const enc = (o: unknown) => Buffer.from(JSON.stringify(o)).toString("base64");
  return `${enc({ alg: "HS256", typ: "JWT" })}.${enc({
    sub: "user-id-artist", email: "rafaela@tinta-alma.com", given_name: "rafaela", tenant_id: STUDIO_ID,
    [MS_ROLE_CLAIM]: "artist", exp: Math.floor(Date.now() / 1000) + 3 * 86_400,
  })}.fakesig`;
}

// Sample people, not real ones.
const base = {
  studioId: STUDIO_ID, artistId: "a1", durationMinutes: 60, notes: null, createdAt: at("08:00"), clientUserId: "u-c",
  depositStatus: "Paid", depositAmount: 50, desiredPlacementLocations: ["Left forearm"], attachments: [], readiness: { required: 0, satisfied: 0 },
};
const SESSIONS = [
  { ...base, id: "t1", clientId: "c1", clientName: "Genti B.", date: at("10:30"), endDate: at("13:30"), status: "Completed", serviceName: "Fineline script" },
  {
    ...base, id: "t2", clientId: "c2", clientName: "Ana L.", date: at("14:00"), endDate: at("18:00"), status: "Confirmed",
    serviceName: "Blackwork sleeve, session 2", tattooDescription: "Continue the botanical sleeve from the elbow down.",
    attachments: [
      { url: "/images/ui/dotwork-ink.webp", category: "Reference" },
      { url: "/images/ui/dotwork-ivory.webp", category: "Reference" },
    ],
    readiness: { required: 4, satisfied: 2 },
  },
  { ...base, id: "t3", clientId: "c3", clientName: "Mira S.", date: at("18:30"), endDate: at("19:30"), status: "Pending", serviceName: "Consultation" },
];
const label = (key: string, satisfied: boolean, text: string) => ({ key, label: text, satisfied, state: satisfied ? "Done" : "Not yet", followUp: null });
const PREPARATION = {
  appointmentId: "t2",
  items: [label("DepositPaid", true, "Deposit"), label("IntakeForm", true, "Intake form"), label("ConsentForm", false, "Consent form"), label("ReferenceImage", false, "Reference image")],
  deposit: null,
};

async function openToday(page: Page, width: number, height: number = 844): Promise<void> {
  await page.clock.install({ time: new Date(at("14:20")) });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width, height });
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) =>
    route.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL" })));
  await page.route("**/api/v1/appointments?*", (route) => route.fulfill(json(SESSIONS)));
  await page.route("**/api/v1/appointments/*/preparation", (route) => route.fulfill(json(PREPARATION)));
  await loginAs(page, artistToken(), "rafaela@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto("/today");
  await expect(page.getByTestId("today-main-card")).toBeVisible();
}

async function sideways(page: Page): Promise<number> {
  return page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
}

async function topOf(page: Page, testId: string, nth = 0): Promise<number> {
  return (await page.getByTestId(testId).nth(nth).boundingBox())!.y;
}

test("artist today: finished, the now-line, the session in progress on paper, then later, at 390 and 320", async ({ page }) => {
  await openToday(page, 390);
  for (const width of [390, 320]) {
    await page.setViewportSize({ width, height: 844 });
    const now = page.getByTestId("today-now-line");
    await expect(now).toContainText("14:20");
    // Order down the page: Genti (finished), the line, Ana (in progress), Mira (requested).
    const compact0 = await topOf(page, "today-compact-card", 0);
    const line = await topOf(page, "today-now-line");
    const main = await topOf(page, "today-main-card");
    const compact1 = await topOf(page, "today-compact-card", 1);
    expect(compact0 < line && line < main && main < compact1).toBe(true);
    const card = page.getByTestId("today-main-card");
    await expect(card.getByRole("heading", { level: 2 })).toHaveText("Ana L.");
    await expect(card.getByTestId("main-card-eyebrow")).toHaveText("In progress");
    await expect(card.getByText("Preparation: 2 of 4 done")).toBeVisible();
    await expect(card.getByRole("list", { name: "Preparation steps" }).getByRole("listitem")).toHaveCount(4);
    // The 56px primary action, the column's full width.
    const open = await card.getByRole("link", { name: "Open appointment" }).boundingBox();
    const box = await card.boundingBox();
    expect(open!.height).toBeGreaterThanOrEqual(56);
    expect(open!.width).toBeGreaterThan(box!.width - 2 * 24 - 2);
    // The client's name at 44px.
    expect(await card.getByRole("heading", { level: 2 }).evaluate((el) => getComputedStyle(el).fontSize)).toBe("44px");
    expect(await sideways(page), `the page scrolls sideways at ${width}px`).toBeLessThanOrEqual(0);
  }
  // Paper in both schemes: ivory with ink text.
  const card = page.getByTestId("today-main-card");
  expect(await card.evaluate((el) => getComputedStyle(el).backgroundColor)).toBe("rgb(245, 241, 232)");
  expect(await card.evaluate((el) => getComputedStyle(el).color)).toBe("rgb(25, 22, 29)");
  // Later and requested: the dashed shape, saying so.
  const later = page.getByTestId("today-compact-card").nth(1);
  await expect(later.getByText("Requested")).toBeVisible();
  expect(await later.getByRole("heading", { level: 2 }).evaluate((el) => getComputedStyle(el.parentElement!).borderTopStyle)).toBe("dashed");
});

test("artist today at 400 % (320x256) reflows with no sideways scroll", async ({ page }) => {
  await openToday(page, 320, 256);
  expect(await sideways(page)).toBeLessThanOrEqual(0);
  await page.getByTestId("today-main-card").getByRole("link", { name: "Open appointment" }).scrollIntoViewIfNeeded();
  expect(await sideways(page)).toBeLessThanOrEqual(0);
});

test("artist today from 800px: the column is at most 48rem and centred", async ({ page }) => {
  await openToday(page, 1280, 900);
  const main = await page.locator("main").last().boundingBox();
  expect(main!.width).toBeLessThanOrEqual(768);
  const content = await page.locator("main").last().evaluate((el) => {
    const r = el.getBoundingClientRect();
    const parent = el.parentElement!.getBoundingClientRect();
    return { left: r.left - parent.left, right: parent.right - r.right };
  });
  expect(Math.abs(content.left - content.right)).toBeLessThan(2);
});

test("artist today has no WCAG 2.2 AA violations at 390 and 1280, the disclosure open", async ({ page }) => {
  await openToday(page, 390);
  await page.getByTestId("today-main-card").getByRole("button", { name: "Brief and preparation" }).click();
  await expect(page.getByTestId("today-main-card").getByRole("list", { name: "Preparation", exact: true })).toBeVisible();
  const at390 = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  expect(at390.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`)).toEqual([]);
  await page.setViewportSize({ width: 1280, height: 900 });
  const at1280 = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  expect(at1280.violations.map((v) => `${v.id}: ${v.nodes.map((x) => x.target.join(" ")).join(", ")}`)).toEqual([]);
});
