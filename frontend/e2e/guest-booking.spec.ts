import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  answerOutsideRequests, mockApiFallback, mockPublicArtist, mockPublicStudio, PUBLIC_BOOKING_ARTISTS_FIXTURE, PUBLIC_STUDIO_FIXTURE,
} from "./helpers";
import { drawPicture } from "./pictures";

// STUDIO-ARTIST-BOOK (23 Dec 2026), step 3: the signed-out booking page. What it says and sends is in the unit tests; here
// is what only a browser knows: sizes, edges, the pinned header, contrast. Both Chromium projects run this, so every check
// is made on a light and on a dark device.

const json = (value: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(value) });
const BOOK = "/book?studio=tinta-alma";
const INK = "rgb(18, 15, 21)";
const API = "**/api/v1/public/studios/tinta-alma";

/** A week from the day the form asks for: 10:00 to 18:00 in Tirana, each half hour, on every second day. */
const openWeek = (from: string) => {
  const days = Array.from({ length: 7 }, (_, i) => {
    const date = new Date(new Date(`${from}T00:00:00Z`).getTime() + i * 86_400_000).toISOString().slice(0, 10);
    return { date, starts: i % 2 ? Array.from({ length: 16 }, (_, k) => new Date(new Date(`${date}T09:00:00Z`).getTime() + k * 1_800_000).toISOString()) : [] };
  });
  return { from, to: days[6].date, durationMinutes: 60, stepMinutes: 30, days, nextAvailable: days[1].starts[0] };
};

const oneArtist = async (page: Page) => {
  await page.route(`${API}/booking/artists`, (route) => route.fulfill(json([PUBLIC_BOOKING_ARTISTS_FIXTURE[0]])));
  await page.route(`${API}/booking/services`, (route) => route.fulfill(json([])));
};

/** Every state of the page: [name, address, what the server says, h1]. */
const STATES: ReadonlyArray<readonly [name: string, path: string, set: (page: Page) => Promise<void>, h1: string]> = [
  ["one artist, no services", BOOK, oneArtist, "Book an appointment"],
  ["two artists and services", BOOK, async () => undefined, "Book an appointment"],
  // One long word each, as real names often are.
  ["long names", BOOK, async (page) => {
    await page.route(API, (route) => route.fulfill(json({ ...PUBLIC_STUDIO_FIXTURE, name: "Tattoostudio Schwarzwaldkunstwerkstatt", logoUrl: null, addressLine1: "Rruga Konferencaepezesevestreet 5" })));
    await page.route(`${API}/booking/artists`, (route) => route.fulfill(json([{ ...PUBLIC_BOOKING_ARTISTS_FIXTURE[0], name: "Maximilianoalessandro Bertolinifontana" }])));
  }, "Book an appointment"],
  ["a studio where nobody can be booked", BOOK, async (page) => {
    await page.route(API, (route) => route.fulfill(json({ ...PUBLIC_STUDIO_FIXTURE, artists: [], showBookingCta: false })));
  }, "Book an appointment"],
  ["a studio that isn't there", BOOK, async (page) => { await page.route(API, (route) => route.fulfill(json({ status: 404 }, 404))); }, "We can’t find this studio"],
  ["no studio in the address", "/book", async () => undefined, "Book an appointment"],
];
const [ONE_ARTIST, TWO_ARTISTS] = STATES;

async function open(page: Page, [, path, set, h1]: (typeof STATES)[number], { notice = false, text = "100%" } = {}) {
  if (!notice) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.addInitScript((size) => {
    document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = size; });
  }, text);
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await mockPublicStudio(page);
  await mockPublicArtist(page);
  await page.route(`${API}/booking/artists`, (route) => route.fulfill(json(PUBLIC_BOOKING_ARTISTS_FIXTURE)));
  await page.route(`${API}/booking/availability*`, (route) => route.fulfill(json({ available: true, reason: null })));
  await page.route(`${API}/booking/available-slots*`, (route) =>
    route.fulfill(json(openWeek(new URL(route.request().url()).searchParams.get("from")!))));
  await set(page);
  await page.goto(path);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(h1);
  await page.waitForLoadState("networkidle");
  await page.evaluate(() => document.fonts.ready);
}

const settle = (page: Page) => page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));

/** Every box and every line of text that ends past the screen, hidden text aside. */
const pastTheScreen = (page: Page) => page.evaluate(() => {
  const vw = document.documentElement.clientWidth;
  const past: string[] = [];
  const say = (node: Node) => (node.textContent ?? "").trim().slice(0, 30);
  // Radix keeps a hidden native <select> beside each of its lists.
  const hidden = ".sr-only, script, style, select[aria-hidden]";
  for (const el of document.body.querySelectorAll("*")) {
    if (el.closest(hidden)) continue;
    const box = el.getBoundingClientRect();
    if (box.width > 0 && box.right > vw + 0.5) past.push(`${el.tagName} "${say(el)}"`);
  }
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
  for (let n = walker.nextNode(); n; n = walker.nextNode()) {
    if (n.parentElement?.closest(hidden)) continue;
    const range = document.createRange();
    range.selectNodeContents(n);
    if ([...range.getClientRects()].some((r) => r.width > 0 && r.right > vw + 0.5)) past.push(`text "${say(n)}"`);
  }
  if (document.documentElement.scrollWidth > vw) past.push("the page scrolls sideways");
  return past;
});

const violations = async (page: Page, include?: string) => {
  const builder = new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"]);
  const found = await (include ? builder.include(include) : builder).analyze();
  return found.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html.slice(0, 160)).join(" | ")}`);
};

for (const state of STATES) {
  test(`${state[0]}: ink, on the logo's line, 44px targets, 14px text at least, nothing past the screen`, async ({ page }) => {
    await open(page, state);
    const wrong: string[] = [];
    for (const width of [1440, 1100, 768, 390, 320]) {
      await page.setViewportSize({ width, height: 900 });
      await settle(page);
      const found = await page.evaluate(() => {
        const shown = (el: Element) => el.getClientRects().length > 0 && !el.closest(".sr-only") && getComputedStyle(el).visibility !== "hidden";
        const left = (el: Element) => el.getBoundingClientRect().left;
        const header = document.querySelector("header")!;
        const logo = [...header.querySelectorAll('a[aria-label^="TattooOS"] span')].find(shown)!;
        const height = (el: Element) => Math.round(el.getBoundingClientRect().height * 10) / 10;
        const name = (el: Element) => `${el.ariaLabel || el.id || el.textContent?.trim().slice(0, 40)} ${height(el)}px`;
        // A link in a sentence is as tall as its line; a box is pressed on its label.
        const targets = [...document.querySelectorAll<HTMLElement>("a, button, summary, input, textarea")]
          .filter((el) => shown(el) && !el.closest("p") && el.getAttribute("type") !== "file")
          .map((el) => (el.getAttribute("type") === "checkbox" ? el.closest("label")! : el));
        const fields = [...document.querySelectorAll<HTMLElement>("form input:not([type=checkbox]):not([type=file]), form [role=combobox], form [type=submit]")].filter(shown);
        const tiny = new Set<string>();
        const walker = document.createTreeWalker(document.querySelector("main")!, NodeFilter.SHOW_TEXT);
        for (let n = walker.nextNode(); n; n = walker.nextNode()) {
          const parent = n.parentElement!;
          if (n.textContent?.trim() && shown(parent) && !parent.closest("select, svg") && parseFloat(getComputedStyle(parent).fontSize) < 14) tiny.add(n.textContent.trim().slice(0, 30));
        }
        return {
          ground: getComputedStyle(document.querySelector("[data-client-page]")!).backgroundColor,
          header: Math.round(header.getBoundingClientRect().height),
          offLine: Math.round(Math.abs(left(logo) - left(document.querySelector("h1")!))),
          // The switch is 28px high with a 44px area around it (toggle-switch.tsx).
          small: targets.filter((el) => height(el) < 43.5 && el.getAttribute("role") !== "switch").map(name),
          lowFields: fields.filter((el) => height(el) < 47.5).map(name),
          tiny: [...tiny],
        };
      });
      const all = { ...found, past: await pastTheScreen(page) };
      const right = { ground: INK, header: 65, offLine: 0, small: [], lowFields: [], tiny: [], past: [] };
      if (JSON.stringify(all) !== JSON.stringify(right)) wrong.push(`${width}px: ${JSON.stringify(all)}`);
    }
    expect(wrong).toEqual([]);
  });

  test(`${state[0]}: axe finds nothing, wide and on a phone`, async ({ page }) => {
    await open(page, state);
    for (const width of [1440, 390]) {
      await page.setViewportSize({ width, height: 900 });
      expect(await violations(page), `${width}px`).toEqual([]);
    }
  });

  test(`${state[0]}: at 200% text nothing runs past a small phone`, async ({ page }) => {
    await page.setViewportSize({ width: 320, height: 640 });
    await open(page, state, { text: "200%" });
    for (const width of [320, 360, 390]) {
      await page.setViewportSize({ width, height: 640 });
      await settle(page);
      expect(await pastTheScreen(page), `${width}px`).toEqual([]);
    }
  });
}

test("one artist: chosen without a question, with open times at once and nothing to lose on the way back", async ({ page }) => {
  const askedFor: (string | null)[] = [];
  page.on("request", (request) => { if (request.url().includes("available-slots")) askedFor.push(new URL(request.url()).searchParams.get("artistId")); });
  await open(page, ONE_ARTIST);
  await expect(page.getByText("With Rafaela Costa at Tinta & Alma Tattoo Collective, Tirana.", { exact: false })).toBeVisible();
  await expect(page.getByRole("combobox", { name: /^artist/i })).toHaveCount(0);
  await expect(page.getByRole("switch")).toHaveCount(0);
  expect(new Set(askedFor)).toEqual(new Set([PUBLIC_BOOKING_ARTISTS_FIXTURE[0].artistId]));
  const day = page.getByRole("button", { name: /16 open/ }).first();
  await day.click();
  await page.getByRole("button", { name: "10:00", exact: true }).click();
  await expect(page.getByLabel("Date and time")).toHaveValue(/T10:00$/);
});

test("the form with every problem, filled in, and sent: axe finds nothing, and the focus lands on what comes next", async ({ page }) => {
  await open(page, ONE_ARTIST);
  await page.setViewportSize({ width: 390, height: 844 });
  await page.getByRole("button", { name: "Send request" }).click();
  const summary = page.getByRole("alert", { name: /things to fix/i });
  await expect(summary).toBeFocused();
  expect(await violations(page), "every problem").toEqual([]);
  expect(await pastTheScreen(page)).toEqual([]);

  await page.route(`${API}/booking/presign`, (route) => route.fulfill(json({ uploadUrl: "http://localhost:5173/upload", publicUrl: "/images/home/engraved-plate-480.webp" })));
  await page.route("**/upload", (route) => route.fulfill({ status: 200, body: "" }));
  let sent: Record<string, unknown> | null = null;
  await page.route(`${API}/book`, (route) => {
    sent = route.request().postDataJSON() as Record<string, unknown>;
    return route.fulfill(json({ message: "ok" }));
  });
  await page.getByRole("button", { name: /16 open/ }).first().click();
  await page.getByRole("button", { name: "10:00", exact: true }).click();
  await page.getByLabel("What would you like done?").fill("A small rose");
  await page.getByRole("button", { name: "Back of the body" }).click();
  await page.getByRole("checkbox", { name: "Upper back" }).check();
  await expect(page.getByText("Chosen: Upper back")).toBeVisible();
  const picture = { name: "photo.png", mimeType: "image/png", buffer: await drawPicture(page, "image/png", 200, 200) };
  for (const kind of ["AreaPhoto", "Reference"]) await page.locator(`#images-${kind}-file`).setInputFiles(picture);
  await expect(page.getByRole("img", { name: /^(Photo of the area|Reference images)$/ })).toHaveCount(2);
  await page.getByLabel("First name").fill("Ana");
  await page.getByLabel("Last name").fill("Silva");
  await page.getByLabel("Email").fill("ana@example.com");
  await page.getByLabel("Phone", { exact: false }).last().fill("691234567");
  const news = page.getByRole("checkbox", { name: "Sign up for news and updates" });
  await expect(news).not.toBeChecked();
  expect(await violations(page), "filled in").toEqual([]);
  expect(await pastTheScreen(page)).toEqual([]);

  await page.getByRole("button", { name: "Send request" }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Check your email" })).toBeFocused();
  expect(sent).toMatchObject({ firstName: "Ana", marketingOptIn: false, booking: { artistId: PUBLIC_BOOKING_ARTISTS_FIXTURE[0].artistId, desiredPlacementLocations: ["upper_back"] } });
  expect(await violations(page), "sent").toEqual([]);
});

test("a list opens in the page's own look, with choices big enough to tap", async ({ page }) => {
  await open(page, TWO_ARTISTS);
  await page.setViewportSize({ width: 390, height: 844 });
  for (const name of [/^artist/i, /^service/i, /style/i, /how did you hear/i, "Country code"]) {
    await page.getByRole("combobox", { name }).click();
    const options = page.getByRole("option");
    await expect(options.first()).toBeVisible();
    const box = (await options.first().boundingBox())!;
    expect(box.height, String(name)).toBeGreaterThanOrEqual(43.5);
    expect(await violations(page, '[role="listbox"]'), String(name)).toEqual([]);
    await page.keyboard.press("Escape");
    await expect(options).toHaveCount(0);
  }
});

test("a flash design comes along from the artist's page", async ({ page }) => {
  await open(page, TWO_ARTISTS);
  await page.goto("/artist/rafaela-costa");
  await page.getByRole("link", { name: "Book this design" }).click();
  await expect(page.getByText("Booking flash design: Rosemary branch")).toBeVisible();
  await expect(page.getByLabel("What would you like done?")).toHaveValue('Flash design: "Rosemary branch".');
  await expect(page.getByRole("combobox", { name: /^artist/i })).toContainText("Rafaela Costa");
});

// The same free space as on the studio's page (client-pages.spec.ts); there is no Book bar here, so more of it.
for (const [width, height, text, notice, atLeast] of [
  [320, 568, "100%", true, 280], [320, 568, "200%", true, 100], [320, 568, "200%", false, 568],
  [390, 664, "100%", true, 380], [390, 664, "200%", true, 250], [390, 664, "200%", false, 664],
] as const) {
  test(`at ${width}×${height}, ${text} text, cookie notice ${notice ? "open" : "closed"}: at least ${atLeast}px of the page`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    await open(page, ONE_ARTIST, { notice, text });
    const free = await page.evaluate(async () => {
      window.scrollTo(0, 900);
      await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
      const top = Math.max(0, document.querySelector("header")!.getBoundingClientRect().bottom);
      return (document.querySelector("[aria-label='Cookie consent']")?.getBoundingClientRect().top ?? window.innerHeight) - top;
    });
    expect(free).toBeGreaterThanOrEqual(atLeast);
  });
}
