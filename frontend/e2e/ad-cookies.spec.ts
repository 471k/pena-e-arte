import { test, expect, type BrowserContext, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { OWNER_TOKEN, mockApiFallback, mockAuthLogin, mockHomeRows, mockPublicStudio } from "./helpers";

// META-PIXEL §6, in a real browser, on a second dev server that has a (made-up) pixel id: playwright.config.ts.
// Nothing reaches Meta: every request to its hosts is recorded and answered or aborted here.

const META_HOSTS = /(^|\.)(facebook\.com|facebook\.net|fbcdn\.net)$/;
const PAGES = ["/features", "/pricing", "/faq", "/register"] as const;
const COOKIE = "tattooos_ad_cookies";

/**
 * Does what Meta's script does with what we give it (read from version 2.9.451, 25 Dec 2026): it works the queue off and
 * locks itself at `init` until the pixel's settings are there; it reads the address when it sends; without our four flags
 * it also reports route changes and clicks, and counts one page view per page load.
 */
const STAND_IN = `(() => {
  const fbq = window.fbq;
  let isLocked = false, viewed = false, noClicks = false;
  const send = (event) => { new Image().src = "https://www.facebook.com/tr/?ev=" + event + "&dl=" + encodeURIComponent(location.href) + "&rl=" + encodeURIComponent(document.referrer); };
  const run = (args) => {
    if (isLocked && args[0] !== "consent") return void fbq.queue.push(args);
    if (args[0] === "set" && args[1] === "autoConfig") noClicks = args[2] === false;
    if (args[0] === "init") {
      isLocked = true;
      const settings = document.createElement("script");
      settings.src = "https://connect.facebook.net/signals/config/" + args[1];
      settings.onload = () => { isLocked = false; drain(); };
      document.head.append(settings);
      document.cookie = "_fbp=fb.0.1.2; Path=/";
      document.cookie = "_fbc=fb.0.1.3; Path=/";
      localStorage.setItem("multiFbc", "fb.0.1.3");
    }
    if (args[0] === "track") {
      if (args[1] === "PageView" && viewed && !fbq.allowDuplicatePageViews) return;
      viewed ||= args[1] === "PageView";
      send(args[1]);
    }
  };
  const drain = () => { while (fbq.queue.length && !isLocked) run(fbq.queue.shift()); };
  fbq.callMethod = (...args) => run(args);
  if (!fbq.disablePushState) { const push = history.pushState; history.pushState = function (...args) { push.apply(this, args); send("PageView"); }; }
  drain();
  document.addEventListener("click", () => { if (!noClicks) send("SubscribedButtonClick"); }, true);
})();`;

interface Meta {
  /** Every request to a Meta host, as it left. */
  requests: string[];
  /** The events among them, as "PageView /pricing". */
  events: string[];
}

/** `script`: how long Meta's script takes, or "blocked". `settings`: how long the pixel's settings take after it. */
async function watchMeta(page: Page, { script = 0, settings = 0 }: { script?: number | "blocked"; settings?: number } = {}): Promise<Meta> {
  const meta: Meta = { requests: [], events: [] };
  page.on("request", (request) => {
    const url = new URL(request.url());
    if (!META_HOSTS.test(url.hostname)) return;
    meta.requests.push(request.url());
    if (url.pathname === "/tr/") meta.events.push(`${url.searchParams.get("ev")} ${new URL(url.searchParams.get("dl")!).pathname}`);
  });
  await page.route((url) => META_HOSTS.test(url.hostname), async (route) => {
    const { pathname } = new URL(route.request().url());
    const delay = pathname === "/en_US/fbevents.js" ? script : pathname.startsWith("/signals/config/") ? settings : "blocked";
    if (delay === "blocked") return route.abort();
    await new Promise((resolve) => setTimeout(resolve, delay));
    return route.fulfill({ contentType: "text/javascript", body: pathname === "/en_US/fbevents.js" ? STAND_IN : "" });
  });
  return meta;
}

/** Everything the public pages load beside the page itself. */
async function mockSite(page: Page): Promise<void> {
  await page.route((url) => url.protocol === "https:" && !META_HOSTS.test(url.hostname), (route) => route.abort());
  await mockApiFallback(page);
  await mockHomeRows(page);
  await mockPublicStudio(page);
}

const answer = (context: BrowserContext, baseURL: string | undefined, value: "allow" | "essential"): Promise<void> =>
  context.addCookies([{ name: COOKIE, value, url: baseURL! }]);
const notice = (page: Page) => page.getByRole("region", { name: "Cookie consent" });
const cookieNames = async (context: BrowserContext): Promise<string[]> => (await context.cookies()).map((c) => c.name).sort();
/** Long enough for a page view that would leave late (it asks every half second). */
const settle = (page: Page): Promise<void> => page.waitForTimeout(1_200);

/** The header's and the page's own links: the router changes the page, nothing reloads. */
async function clickThrough(page: Page, to: (typeof PAGES)[number]): Promise<void> {
  await page.getByRole("banner").locator(`a[href="${to}"]`).first().click();
  await expect(page).toHaveURL(new RegExp(`${to}$`));
}

for (const isAnswered of [false, true]) {
  test(`${isAnswered ? "after Essential only" : "without an answer"}: no page contacts Meta`, async ({ page, context }) => {
    const meta = await watchMeta(page);
    await mockSite(page);
    if (isAnswered) {
      await page.goto("/pricing");
      await page.getByRole("button", { name: "Essential only" }).click();
    }
    for (const path of [...PAGES, "/", "/s/tinta-alma", "/book"]) {
      await page.goto(path);
      await expect(page.getByRole("main").first()).toBeVisible();
      await expect(notice(page)).toBeVisible({ visible: !isAnswered });
      await settle(page);
    }
    expect(meta.requests).toEqual([]);
    expect((await cookieNames(context)).filter((name) => name.startsWith("_fb"))).toEqual([]);
  });
}

test("after a yes: one page view for each of the four pages, opened one after another without a reload", async ({ page }) => {
  const meta = await watchMeta(page);
  await mockSite(page);
  await page.goto("/features");
  await page.getByRole("button", { name: "Allow ad cookies" }).click();
  await expect.poll(() => meta.events).toEqual(["PageView /features"]);

  for (const path of ["/pricing", "/faq", "/register"] as const) {
    await clickThrough(page, path);
    await expect.poll(() => meta.events.at(-1)).toBe(`PageView ${path}`);
  }
  await settle(page);
  expect(meta.events).toEqual(PAGES.map((path) => `PageView ${path}`));
  expect(meta.requests.filter((url) => url.endsWith("/fbevents.js"))).toHaveLength(1);
});

test("after a yes: nothing from any other page, not even the script", async ({ page, context, baseURL }) => {
  await answer(context, baseURL, "allow");
  const meta = await watchMeta(page);
  await mockSite(page);
  for (const path of ["/", "/discover", "/login", "/s/tinta-alma", "/book", "/share/a-secret", "/embed/tinta-alma"]) {
    await page.goto(path);
    await settle(page);
  }
  expect(meta.requests).toEqual([]);
});

test("someone who came from a page with a secret in its address isn't counted: Meta would read that address", async ({ page, context, baseURL }) => {
  await answer(context, baseURL, "allow");
  const meta = await watchMeta(page);
  await mockSite(page);
  await page.goto("/reset-password?token=a-secret&email=someone%40example.com");
  // What a new tab does: a full load, with the page it came from in document.referrer.
  await page.evaluate(() => { const link = document.createElement("a"); link.href = "/pricing"; document.body.append(link); link.click(); });
  await expect(page).toHaveURL(/\/pricing$/);
  expect(await page.evaluate(() => document.referrer)).toContain("a-secret");
  await settle(page);
  await clickThrough(page, "/faq");
  await settle(page);
  expect(meta.requests).toEqual([]);
});

/** What the sign-up asks for. Before the page opens: it looks the first country's currency up as soon as it loads. */
async function mockSignUp(page: Page): Promise<void> {
  await page.route("https://nominatim.openstreetmap.org/**", (route) => route.fulfill({
    contentType: "application/json",
    body: JSON.stringify({ address: { city: "Durr\u00ebs", country: "Albania", country_code: "al", road: "Rruga Taulantia" } }),
  }));
  await page.route("**/api/v1/public/countries/*/default-currency", (route) => route.fulfill({ json: { countryCode: "AL", currency: "ALL" } }));
  await page.route("**/api/v1/auth/register/studio-owner", (route) => route.fulfill({
    status: 201, json: { id: "s1", name: "Tinta & Alma", slug: "tinta-alma", city: "Durr\u00ebs", trialExpiresAt: "2099-01-01T00:00:00Z", isActive: true },
  }));
  await mockAuthLogin(page, OWNER_TOKEN);
}

/** From an empty sign-up form to the dashboard. */
async function signUp(page: Page): Promise<void> {
  await page.getByLabel("Email").fill("owner@tinta-alma.com");
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByLabel("Confirm password", { exact: true }).fill("Password123!");
  await page.getByRole("button", { name: "Next: your studio" }).click();
  await page.getByLabel("Studio name").fill("Tinta & Alma");
  await page.locator(".leaflet-container").click();
  await expect(page.getByLabel("City")).toHaveValue("Durr\u00ebs");
  await expect(page.locator("#currency")).toContainText("ALL");
  await page.getByRole("button", { name: "Start your free trial" }).click();
  await expect(page).toHaveURL(/\/dashboard/);
}

test("a studio sign-up is counted once, and nothing leaves from the signed-in pages after it", async ({ page, context, baseURL }) => {
  await answer(context, baseURL, "allow");
  const meta = await watchMeta(page);
  await mockSite(page);
  await mockSignUp(page);
  await page.goto("/register");
  await expect.poll(() => meta.events).toEqual(["PageView /register"]);
  await signUp(page);

  await page.getByRole("button", { name: "Manage studio" }).click();
  for (const [name, path] of [["Studio Settings", /\/studios\/me$/], ["Billing", /\/billing$/]] as const) {
    await page.getByRole("link", { name, exact: true }).click();
    await expect(page).toHaveURL(path);
    await settle(page);
  }
  expect(meta.events).toEqual(["PageView /register", "CompleteRegistration /register"]);
});

test("a blocked Meta script changes nothing about the sign-up", async ({ page, context, baseURL }) => {
  await answer(context, baseURL, "allow");
  const meta = await watchMeta(page, { script: "blocked" });
  const errors: string[] = [];
  page.on("pageerror", (error) => errors.push(error.message));
  await mockSite(page);
  await mockSignUp(page);
  await page.goto("/register");
  await signUp(page);
  expect(meta.requests).toHaveLength(1);
  expect(meta.events).toEqual([]);
  expect(errors).toEqual([]);
});

for (const [slow, delays] of [["script", { script: 1_500 }], ["settings", { settings: 1_500 }]] as const) {
  test(`leaving a page before Meta is ready (a slow ${slow}): neither page is sent`, async ({ page, context, baseURL }) => {
    await answer(context, baseURL, "allow");
    const meta = await watchMeta(page, delays);
    await mockSite(page);
    await page.goto("/pricing", { waitUntil: "commit" });
    await expect.poll(() => meta.requests.length).toBe(slow === "script" ? 1 : 2);
    await page.getByRole("banner").getByRole("link", { name: "Sign in" }).first().click();
    await expect(page).toHaveURL(/\/login$/);
    await page.waitForTimeout(2_500);
    expect(meta.events).toEqual([]);
  });
}

test("withdrawing through Cookie settings: nothing more without a reload, and Meta's traces are gone", async ({ page, context }) => {
  const meta = await watchMeta(page);
  await mockSite(page);
  await page.goto("/pricing");
  await page.getByRole("button", { name: "Allow ad cookies" }).click();
  await expect.poll(() => meta.events).toEqual(["PageView /pricing"]);
  expect(await cookieNames(context)).toEqual(["_fbc", "_fbp", COOKIE]);

  await page.getByRole("button", { name: "Cookie settings" }).click();
  await expect(notice(page)).toBeFocused();
  await expect(notice(page)).toContainText("Ad cookies are allowed now.");
  await page.getByRole("button", { name: "Essential only" }).click();
  await expect(page.getByRole("button", { name: "Cookie settings" })).toBeFocused();

  expect(await cookieNames(context)).toEqual([COOKIE]);
  expect(await page.evaluate(() => localStorage.getItem("multiFbc"))).toBeNull();
  const before = meta.requests.length;
  await clickThrough(page, "/faq");
  await clickThrough(page, "/register");
  await settle(page);
  expect(meta.requests).toHaveLength(before);
});

test("the whole choice works with the keyboard alone", async ({ page, context }) => {
  await watchMeta(page);
  await mockSite(page);
  await page.goto("/faq");
  await expect(notice(page)).toBeVisible();

  await page.getByRole("button", { name: "Allow ad cookies" }).focus();
  await page.keyboard.press("Tab");
  await expect(page.getByRole("button", { name: "Essential only" })).toBeFocused();
  await page.keyboard.press("Enter");
  await expect(notice(page)).toBeHidden();

  await page.getByRole("button", { name: "Cookie settings" }).focus();
  await page.keyboard.press("Enter");
  await expect(notice(page)).toBeFocused();
  await expect(notice(page)).toContainText("Ad cookies are off now.");
  await page.keyboard.press("Escape");
  await expect(notice(page)).toBeHidden();
  await expect(page.getByRole("button", { name: "Cookie settings" })).toBeFocused();
  expect((await context.cookies()).find((c) => c.name === COOKIE)?.value).toBe("essential");
});

for (const colorScheme of ["light", "dark"] as const) {
  test(`the notice has no accessibility findings, ${colorScheme}`, async ({ page }) => {
    await page.emulateMedia({ colorScheme });
    await watchMeta(page);
    await mockSite(page);
    for (const path of ["/pricing", "/register", "/privacy", "/discover"]) {
      await page.goto(path);
      await expect(notice(page)).toBeVisible();
      const { violations } = await new AxeBuilder({ page }).include("[data-cookie-banner]").withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
      expect(violations.map((v) => `${path} ${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)).toEqual([]);
    }
  });
}

for (const width of [320, 390, 1280]) for (const text of [100, 200]) {
  test(`the notice covers nothing at the end of a page, ${width}px wide, text at ${text}%`, async ({ page }) => {
    await page.setViewportSize({ width, height: 844 });
    await watchMeta(page);
    await mockSite(page);
    for (const path of ["/register", "/features", "/pricing", "/faq", "/", "/discover", "/privacy", "/login"]) {
      await page.goto(path);
      await expect(notice(page)).toBeVisible();
      await page.evaluate((percent) => { document.documentElement.style.fontSize = `${percent}%`; }, text);
      const settings = page.getByRole("button", { name: "Cookie settings" });
      await expect(settings).toBeAttached();
      await page.waitForTimeout(300);
      await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight));
      await page.waitForTimeout(150);

      const found = await page.evaluate(() => {
        const bar = document.querySelector("[data-cookie-banner]")!.getBoundingClientRect();
        const footer = document.querySelector("footer")!.getBoundingClientRect();
        const buttons = [...document.querySelectorAll("[data-cookie-banner] button")].map((b) => b.getBoundingClientRect());
        return {
          footerClear: Math.round(bar.top - footer.bottom) >= -1,
          sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          sameSize: buttons.length === 2 && Math.abs(buttons[0].width - buttons[1].width) <= 1 && Math.abs(buttons[0].height - buttons[1].height) <= 1,
          tall: buttons.every((b) => b.height >= 44),
        };
      });
      expect(found, path).toEqual({ footerClear: true, sideways: 0, sameSize: true, tall: true });
    }
  });
}
