import { test, expect, type Locator, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  STUDIO_ID, OWNER_TOKEN, CLIENT_TOKEN, ARTIST_TOKEN, makeJwt, answerOutsideRequests, loginAs, mockApiFallback, mockHomeRows,
  mockPublicStudio,
} from "./helpers";

// SUPPORT-ASSISTANT 16.1 (24 Dec 2026): the round help button and its window, where a real layout decides: what the button
// covers, what the page behind the window still takes, and what the window looks like on a phone. The light and dark
// projects give both schemes. Who gets which articles, the keys and the focus are the unit tests' part (features/support).

const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};
const PLAN = {
  id: "plan-solo", name: "Solo", currency: "EUR", yearlyDiscountPercent: null, yearlySavingAmount: null, yearlyMonthsFree: null,
  allowBrandingRemoval: false, subscriberCount: 1, maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null,
  maxStorageGb: 5, maxLocations: null, allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
  prices: [{ id: "price-solo", interval: "Monthly", price: 19, isActive: true }],
};
const DESKTOP = { width: 1280, height: 800 };
const PHONE = { width: 390, height: 844 };

const helpButton = (page: Page): Locator => page.getByRole("button", { name: "Open help" });
const helpWindow = (page: Page): Locator => page.getByRole("dialog", { name: "Help" });

async function openHelp(page: Page): Promise<Locator> {
  await helpButton(page).click();
  await expect(helpWindow(page).getByRole("tab", { name: "All articles" })).toBeVisible();
  return helpWindow(page);
}

async function prepare(page: Page, { notice = false, text200 = false } = {}): Promise<void> {
  if (!notice) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json(STUDIO)));
  await page.route("**/api/v1/platform/plans", (route) => route.fulfill(json([PLAN])));
  await mockHomeRows(page);
  await mockPublicStudio(page);
}

const signIn = (page: Page, token: string, email: string): Promise<void> => loginAs(page, token, email, /^(?!.*\/login).+/);
const signInAsOwner = (page: Page): Promise<void> => signIn(page, OWNER_TOKEN, "owner@tinta-alma.com");

/** What a tap would hit at the element's centre and just inside each corner (of a round one: on its curve): itself, or what lies over it. */
async function covers(element: Locator): Promise<string[]> {
  await expect(element).toBeVisible();
  return element.evaluate((el) => {
    const r = el.getBoundingClientRect();
    // A circle's edge at 45 degrees is 0.147 of its width in from the corner of the box around it.
    const isRound: boolean = parseFloat(getComputedStyle(el).borderTopLeftRadius) >= r.width / 2;
    const inset: number = 3 + (isRound ? r.width * 0.147 : 0);
    const points: Array<[string, number, number]> = [
      ["centre", r.left + r.width / 2, r.top + r.height / 2],
      ["top left", r.left + inset, r.top + inset], ["top right", r.right - inset, r.top + inset],
      ["bottom left", r.left + inset, r.bottom - inset], ["bottom right", r.right - inset, r.bottom - inset],
    ];
    return points.flatMap(([name, x, y]) => {
      const hit = document.elementFromPoint(x, y);
      if (hit && (el === hit || el.contains(hit))) return [];
      return [`${name}: ${hit?.closest("[data-help-button]") ? "the help button" : hit?.closest("button, a, [role]")?.outerHTML.slice(0, 90) ?? "nothing"}`];
    });
  });
}

const SIZES = [
  { width: 320, height: 640, text200: false }, { width: 390, height: 844, text200: false }, { width: 1280, height: 800, text200: false },
  { width: 320, height: 640, text200: true }, { width: 390, height: 844, text200: true }, { width: 1280, height: 800, text200: true },
];
const nameOf = (size: (typeof SIZES)[number]): string => `${size.width}px${size.text200 ? " and 200% text" : ""}`;

for (const size of SIZES) {
  for (const notice of [false, true]) {
    test(`${nameOf(size)}, cookie notice ${notice ? "open" : "closed"}: the button covers neither Book nor Got it`, async ({ page }) => {
      await page.setViewportSize(size);
      await prepare(page, { notice, text200: size.text200 });
      await page.goto("/s/tinta-alma");
      await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
      await expect(helpButton(page)).toBeVisible();

      const bar = page.getByRole("region", { name: "Quick book bar" });
      for (const where of ["the top", "the end"]) {
        if (where === "the end") await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
        if (await bar.isVisible()) {
          await expect.poll(() => covers(bar.getByRole("link")), { message: `Book, at ${where}` }).toEqual([]);
        }
        if (notice) {
          await expect.poll(() => covers(page.getByRole("button", { name: "Got it" })), { message: `Got it, at ${where}` }).toEqual([]);
        }
        if (await hasRoom(page)) expect(await covers(helpButton(page)), `the button itself, at ${where}`).toEqual([]);
        else expect(size.text200 && size.width === 320 && notice, "only there may it have no room").toBe(true);
      }
      if (!size.text200) expect(await bar.isVisible(), "the bar is a phone's").toBe(size.width < 1100);
    });

    test(`${nameOf(size)}, cookie notice ${notice ? "open" : "closed"}: the button doesn't cover the plan editor's Save`, async ({ page }) => {
      await page.setViewportSize(size);
      await prepare(page, { notice, text200: size.text200 });
      await signIn(page, ADMIN_TOKEN, "admin@tattooos.co");
      await page.goto(`/platform/plans/${PLAN.id}/edit`);
      await expect(page.getByLabel("Plan name").or(page.getByLabel("Name")).first()).toBeVisible();
      await expect(helpButton(page)).toBeVisible();

      const save = page.getByRole("button", { name: "Save" }).filter({ visible: true }).first();
      await expect.poll(async () => {
        const over: string[] = await covers(save);
        // Without room, the app's own header lies over Save until the notice is accepted. The button still may not.
        return await hasRoom(page) ? over : over.filter((what) => what.endsWith("the help button"));
      }, { message: "Save" }).toEqual([]);
      if (notice) await expect.poll(() => covers(page.getByRole("button", { name: "Got it" })), { message: "Got it" }).toEqual([]);
      if (await hasRoom(page)) expect(await covers(helpButton(page)), "the button itself").toEqual([]);
      else expect(size.text200 && size.width === 320 && notice, "only there may it have no room").toBe(true);
    });
  }
}

/** False only where the header and the cookie notice fill a small screen between them (320px at 200% text): until the notice is accepted. */
const hasRoom = (page: Page): Promise<boolean> => page.evaluate(() => {
  const header = document.querySelector("header")!.getBoundingClientRect();
  return document.querySelector("[data-help-button]")!.getBoundingClientRect().top >= header.bottom;
});

/** Controls of the page that the button lies over once the page is scrolled to its end. */
const underTheButton = (page: Page): Promise<string[]> => page.evaluate(() => {
  const button = document.querySelector("[data-help-button]")!.getBoundingClientRect();
  return Array.from(document.querySelectorAll<HTMLElement>("#root :is(a, button, input, select, textarea)"))
    .filter((el) => el.checkVisibility() && !el.closest("nav"))
    .filter((el) => {
      const r = el.getBoundingClientRect();
      return r.width > 0 && r.right > button.left && r.left < button.right && r.bottom > button.top && r.top < button.bottom;
    })
    .map((el) => el.outerHTML.slice(0, 120));
});

for (const size of [{ width: 320, height: 640 }, PHONE, DESKTOP]) {
  test(`${size.width}px: at the end of a page nothing is left under the button`, async ({ page }) => {
    await page.setViewportSize(size);
    await prepare(page);
    for (const path of ["/", "/pricing", "/discover", "/s/tinta-alma", "/contact"]) {
      await page.goto(path);
      await expect(page.getByRole("contentinfo").first()).toBeVisible();
      await expect(helpButton(page)).toBeVisible();
      await expect.poll(async () => {
        await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
        return underTheButton(page);
      }, { message: path }).toEqual([]);
    }
  });
}

test("at 1280px the page beside the window can be read, clicked and typed in, and the window stays from page to page", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await prepare(page);
  await signInAsOwner(page);
  await page.goto("/clients");
  const help = await openHelp(page);

  await expect(help).not.toHaveAttribute("aria-modal");
  const [box, header] = await Promise.all([help.boundingBox(), page.locator("header").first().boundingBox()]);
  expect(Math.round(box!.width)).toBe(400);
  expect(box!.height).toBeLessThanOrEqual(640);
  expect(box!.y, "never over the header").toBeGreaterThanOrEqual(header!.y + header!.height);
  expect(box!.y + box!.height, "above the button").toBeLessThanOrEqual((await page.getByRole("button", { name: "Close help" }).boundingBox())!.y);

  await help.getByRole("searchbox", { name: "Search help" }).fill("deposit");
  const search = page.getByRole("main").getByRole("searchbox").or(page.getByRole("main").getByRole("textbox")).first();
  await search.click();
  await page.keyboard.type("Ana");
  await expect(search).toHaveValue("Ana");

  await page.getByRole("navigation").getByRole("link", { name: "Artists" }).click();
  await expect(page).toHaveURL(/\/artists$/);
  await expect(help.getByRole("searchbox", { name: "Search help" })).toHaveValue("deposit");

  // Its own keys still work, and the focus goes back to the button that opened it.
  await help.getByRole("searchbox", { name: "Search help" }).focus();
  await page.keyboard.press("Escape");
  await expect(help).toHaveCount(0);
  await expect(helpButton(page)).toBeFocused();
});

test("beside the page, the window never covers the cookie notice", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await prepare(page, { notice: true });
  await page.goto("/pricing");
  const help = await openHelp(page);

  const notice = page.getByRole("button", { name: "Got it" });
  expect(await covers(notice)).toEqual([]);
  const box = (await help.boundingBox())!;
  const top: number = await notice.evaluate((el) => {
    let edge = el;
    while (edge.parentElement && getComputedStyle(edge).position !== "fixed") edge = edge.parentElement;
    return edge.getBoundingClientRect().top;
  });
  expect(box.y + box.height).toBeLessThanOrEqual(top);
});

for (const size of [PHONE, { width: 844, height: 390 }]) {
  test(`at ${size.width} x ${size.height} the window is a modal sheet over the whole screen, and the page behind it waits`, async ({ page }) => {
    await page.setViewportSize(size);
    await prepare(page);
    await page.goto("/pricing");
    const help = await openHelp(page);

    await expect(help).toHaveAttribute("aria-modal", "true");
    expect(await help.boundingBox()).toEqual({ x: 0, y: 0, ...size });
    expect(await page.evaluate(() => document.getElementById("root")!.inert)).toBe(true);
    await expect(helpButton(page)).toHaveCount(0);
    await expect(help).toBeFocused();
    // The keyboard can't leave for the page: a whole round of Tab stays inside or in the browser's own bar.
    for (let i = 0; i < 12; i++) {
      await page.keyboard.press("Tab");
      expect(await page.evaluate(() => document.getElementById("root")!.contains(document.activeElement))).toBe(false);
    }
    await help.getByRole("button", { name: "Close", exact: true }).click();
    await expect(help).toHaveCount(0);
    await expect(helpButton(page)).toBeFocused();
    expect(await page.evaluate(() => document.getElementById("root")!.inert)).toBe(false);
  });
}

test("on a phone, Go to this page closes the sheet and shows the page", async ({ page }) => {
  await page.setViewportSize(PHONE);
  await prepare(page);
  await signInAsOwner(page);
  const help = await openHelp(page);
  await help.getByRole("searchbox", { name: "Search help" }).fill("add an artist");
  await help.getByRole("button", { name: /^Add an artist to your studio/ }).click();
  await help.getByRole("button", { name: /go to this page/i }).click();

  await expect(help).toHaveCount(0);
  await expect(page).toHaveURL(/\/artists\/new$/);
  await expect(page.getByRole("main")).toBeVisible();
});

test("every excluded page is without the button, and the visitor's pages have it", async ({ page }) => {
  await prepare(page);
  for (const path of ["/embed/tinta-alma", "/share/a-token", "/unsubscribe", "/login", "/register", "/forgot-password"]) {
    await page.goto(path);
    await expect(page.locator("#root > *").first()).toBeAttached();
    await page.waitForLoadState("networkidle");
    await expect(page.locator("[data-help-button]"), path).toHaveCount(0);
  }
});

const TOURS = [
  { role: "client", token: CLIENT_TOKEN, email: "ana@example.com" },
  { role: "artist", token: ARTIST_TOKEN, email: "rafaela@tinta-alma.com" },
  { role: "owner", token: OWNER_TOKEN, email: "owner@tinta-alma.com" },
  { role: "admin", token: ADMIN_TOKEN, email: "admin@tattooos.co" },
] as const;
for (const { role, token, email } of TOURS) {
  test(`the ${role}'s tour starts by itself and ends on the button`, async ({ page }) => {
    test.setTimeout(90_000);
    await page.setViewportSize(DESKTOP);
    await prepare(page);
    await page.route("**/api/v1/artists/me", (route) => route.fulfill({ status: 404, contentType: "application/json", body: "{}" }));
    await page.route("**/api/v1/onboarding/tour-status*", (route) => route.fulfill(json({ hasCompletedTour: false })));
    await signIn(page, token, email);

    const tour = page.locator("[data-onboarding-tour]");
    const counter = tour.getByText(/^\d+ \/ \d+$/);
    await expect(counter).toBeVisible({ timeout: 15_000 });
    // Each click waits for the next stop: a step whose target isn't on this page is skipped after a while.
    for (let i = 0; i < 25 && !(await tour.getByRole("button", { name: "Done" }).isVisible()); i++) {
      const before: string = (await counter.textContent()) ?? "";
      await tour.getByRole("button", { name: "Next" }).click();
      await expect(counter).not.toHaveText(before, { timeout: 15_000 });
    }

    await expect(tour.getByText("Open this any time to get help, or press Shift+? from anywhere.")).toBeVisible();
    await expect.poll(async () => {
      const [spot, target] = await Promise.all([page.getByTestId("tour-spotlight").boundingBox(), helpButton(page).boundingBox()]);
      return Boolean(spot && target && spot.x <= target.x && spot.y <= target.y
        && spot.x + spot.width >= target.x + target.width && spot.y + spot.height >= target.y + target.height);
    }, { message: "the spotlight is around the button" }).toBe(true);
  });
}

// One signed-in page, one ink page and one light public page: the window is a child of <body>, so its colours are the page's.
const SCHEMES = [
  { name: "a signed-in page", path: "/clients", signedIn: true }, { name: "an ink page", path: "/discover", signedIn: false },
  { name: "a light public page", path: "/contact", signedIn: false },
];
for (const { name, path, signedIn } of SCHEMES) {
  for (const size of [DESKTOP, PHONE]) {
    test(`axe finds nothing in the window on ${name} at ${size.width}px, on its list, an article and a request`, async ({ page }) => {
      await page.setViewportSize(size);
      await prepare(page);
      if (signedIn) await signInAsOwner(page);
      await page.goto(path);
      const scan = async (what: string): Promise<void> => {
        const { violations } = await new AxeBuilder({ page }).include('section[role="dialog"]').withTags(WCAG_TAGS).analyze();
        expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
      };
      const button = await new AxeBuilder({ page }).include("[data-help-button]").withTags(WCAG_TAGS).analyze();
      expect(button.violations.map((v) => v.id)).toEqual([]);

      const help = await openHelp(page);
      await scan("the list");
      await help.getByRole("tabpanel").getByRole("button").first().click();
      await expect(help.locator("[data-article-title]")).toBeFocused();
      await scan("an article");
      if (signedIn) {
        await help.getByRole("button", { name: "Talk to a person" }).click();
        await expect(page.getByRole("dialog", { name: "Talk to a person" }).getByLabel("What's it about?")).toBeVisible();
        await scan("a request");
      } else {
        await help.getByRole("link", { name: "Talk to a person" }).click();
        await expect(page).toHaveURL(/\/contact$/);
      }
    });
  }
}

test("the link in the email about a reply leads through the sign-in to the request", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await prepare(page);
  await signInAsOwner(page);
  await page.goto("/?chat=request");

  await expect(page.getByRole("dialog", { name: "Talk to a person" })).toBeVisible();
  await expect(page).not.toHaveURL(/chat=/);
});

test("signed out, that link asks for the sign-in first", async ({ page }) => {
  await prepare(page);
  await page.goto("/?chat=request");
  await expect(page).toHaveURL(/\/login\?redirect=%2F%3Fchat%3Drequest$/);
});
