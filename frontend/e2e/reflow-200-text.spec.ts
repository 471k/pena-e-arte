import { test, expect, type Page } from "@playwright/test";
import { STUDIO_ID, ARTIST_ID, OWNER_TOKEN, CLIENT_TOKEN, ARTIST_TOKEN, mockApiFallback, mockPublicStudio, loginAs, mockHomeRows } from "./helpers";

// Page content at 200% text on the narrowest phones (28 Nov 2026 follow-ups). Each page scrolled sideways on main:
// client bookings 27px (the empty state's button and "Copy share link"), owner dashboard 100px (the page bar's
// button and the three stat cards shrunk to 69px), the artist profile 1px ("Resend invite"), artist Today 6px
// ("Open schedule"), /map 64px at 320 and 145px at 360 ("Register your studio"), /register 30px (the registration
// type toggle). The header and its menus are covered in mobile-header.spec.ts. jsdom can't see any of this.

const ARTIST = {
  id: ARTIST_ID, studioId: STUDIO_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com",
  specializations: [], hourlyRate: null, isActive: true, avatarUrl: null, portfolioImages: [], slug: null,
  userId: "user-id-artist", createdAt: "2024-01-15T10:00:00.000Z", updatedAt: "2024-06-01T10:00:00.000Z",
};

const PAGES: ReadonlyArray<{ name: string; path: string; ready: string; token?: string; email?: string; landing?: RegExp }> = [
  { name: "client bookings", path: "/my-appointments", ready: "main", token: CLIENT_TOKEN, email: "ana@example.com", landing: /\/my-appointments/i },
  { name: "owner dashboard", path: "/dashboard", ready: "[data-testid='numbers-row']", token: OWNER_TOKEN, email: "owner@tinta-alma.com", landing: /^(?!.*\/login).+/ },
  { name: "owner artist profile", path: `/artists/${ARTIST_ID}`, ready: "[role='tablist']", token: OWNER_TOKEN, email: "owner@tinta-alma.com", landing: /^(?!.*\/login).+/ },
  { name: "artist today", path: "/today", ready: "main h1", token: ARTIST_TOKEN, email: "rafaela@tinta-alma.com", landing: /^(?!.*\/login).+/ },
  { name: "public map", path: "/map", ready: "nav a[href='/register']" },
  { name: "register", path: "/register", ready: "[data-testid='register-mode']" },
];

for (const width of [320, 360] as const) {
  for (const p of PAGES) {
    test(`${p.name} at ${width}px and 200% text: no sideways scroll`, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 });
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
      });
      await mockApiFallback(page);
      const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
      await page.route(`**/api/v1/artists/${ARTIST_ID}`, (route) => route.fulfill(json(ARTIST)));
      await page.route("**/api/v1/artists/me", (route) => route.fulfill(json(ARTIST)));
      await page.route(`**/api/v1/artists/${ARTIST_ID}/schedule`, (route) => route.fulfill(json({ schedule: [], timeOff: [] })));
      if (p.token) await loginAs(page, p.token, p.email!, p.landing!);
      await page.goto(p.path);
      await expect(page.locator(p.ready).first()).toBeVisible();
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
        { message: "the page scrolls sideways" }).toBeLessThanOrEqual(0);
    });
  }
}

// SIGNUP-FIXES (20 Dec 2026): the sign-up's second step, with its errors open: the joined web address field, the map with
// its buttons, and the two-column rows are all on it. The page is measured, and every box in the form.
for (const width of [320, 360] as const) {
  test(`/register, the studio step, at ${width}px and 200% text: nothing runs past the screen`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width, height: 800 });
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await mockApiFallback(page);
    await page.route("**/api/v1/public/countries/*/default-currency", (route) =>
      route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ currency: "ALL" }) }));
    await page.goto("/register");
    await page.getByLabel("Email").fill("owner@tinta-alma.com");
    await page.getByLabel("Password", { exact: true }).fill("Password123!");
    await page.getByLabel("Confirm password", { exact: true }).fill("Password123!");
    await page.getByRole("button", { name: "Next: your studio" }).click();
    await expect(page.locator(".leaflet-container")).toBeVisible();
    await page.getByRole("button", { name: "Start your free trial" }).click();
    await expect(page.getByRole("heading", { name: "Fix 5 things to continue" })).toBeVisible();
    await expect.poll(() => page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      const past = Array.from(document.querySelectorAll("main *"))
        .filter((el) => !el.closest(".leaflet-container")) // tiles are larger than the map, which cuts them off
        .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
        .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
      if (document.documentElement.scrollWidth > vw) past.push("the page scrolls sideways");
      return past;
    }), { message: "something on the studio step runs past the screen" }).toEqual([]);
  });
}

// LP1 (2026-12-04): the public marketing pages' CONTENT at 200% text. Scoped to <main>: the shared public header
// (PublicPageHeader: Discover · Sign in · Sign up · <owner link>) does not wrap and already ran 233px past a 320px
// screen at 200% text on main a4df2348 (193px at 360), a header gap no spec covers yet (mobile-header.spec.ts covers
// the four signed-in headers only). Recorded as a follow-up in the LP1 report; this pins that the page body reflows.
for (const width of [320, 360] as const) {
  for (const path of ["/", "/features", "/pricing", "/faq", "/use/booking"]) {
    test(`public ${path} content at ${width}px and 200% text: nothing runs past the screen`, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 });
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
      });
      await mockApiFallback(page);
      await page.goto(path);
      await expect(page.locator("main h1")).toBeVisible();
      await expect.poll(() => page.evaluate(() => {
        const vw = document.documentElement.clientWidth;
        const past = Array.from(document.querySelectorAll("main *"))
          .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
          .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
        // Text lines too: a long word runs past its box without moving the box, which is how /faq's heading scrolled
        // the page 11px sideways at 320px (SMALL-FIXES, 19 Dec 2026) while every element box stayed inside.
        const walker = document.createTreeWalker(document.querySelector("main")!, NodeFilter.SHOW_TEXT);
        for (let n = walker.nextNode(); n; n = walker.nextNode()) {
          if (n.parentElement?.closest(".sr-only")) continue;
          const range = document.createRange();
          range.selectNodeContents(n);
          if (Array.from(range.getClientRects()).some((r) => r.right > vw + 0.5)) past.push(`text "${(n.textContent ?? "").trim().slice(0, 30)}"`);
        }
        return past;
      }), { message: "something in main runs past the screen" }).toEqual([]);
    });
  }
}

// SMALL-FIXES (19 Dec 2026): sign-in's "Keep me signed in" (then "Remember me") / "Forgot password?" row didn't wrap, so
// "Forgot password?" ran past the screen at 320 and 360px with 200% text. The whole page is in account-pages.spec.ts.
for (const width of [320, 360] as const) {
  test(`/login at ${width}px and 200% text: "Forgot password?" and the form stay inside the screen`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width, height: 800 });
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await mockApiFallback(page);
    await page.goto("/login");
    const forgot = page.getByRole("link", { name: "Forgot password?" });
    await expect(forgot).toBeVisible();
    await expect.poll(() => page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      const past: string[] = [];
      const form = document.querySelector("form")!;
      for (const el of Array.from(form.querySelectorAll("*"))) {
        const r = el.getBoundingClientRect();
        if (r.width > 0 && r.right > vw + 0.5) past.push(`${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
      }
      return past;
    }), { message: "something on the sign-in form runs past the screen" }).toEqual([]);
    const box = (await forgot.boundingBox())!;
    expect(box.x).toBeGreaterThanOrEqual(0);
    expect(box.x + box.width).toBeLessThanOrEqual(width);
  });
}

// LP1 (2026-12-04, flag F2): "For studios" replaced "Register studio" in the two public headers without
// re-measuring BRAND_SWAP, because it is narrower. These pin that at the measured minimum widths (Discover 386px,
// PublicPageHeader 410px, ClientPageHeader 464px), signed out, at 100% text: the small lockup still shows and nothing
// scrolls sideways.
for (const c of [{ path: "/discover", width: 386 }, { path: "/contact", width: 410 }, { path: "/s/tinta-alma", width: 464 }] as const) {
  test(`${c.path} header with "For studios" at its measured ${c.width}px: no sideways scroll`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width: c.width, height: 800 });
    await mockApiFallback(page);
    await mockPublicStudio(page);
    await page.goto(c.path);
    await expect(page.getByRole("link", { name: "For studios" }).first()).toBeVisible();
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
      { message: "the page scrolls sideways" }).toBeLessThanOrEqual(0);
  });
}

// LP3 (2026-12-05): the public HEADERS at 200% text on a 320px screen. PublicPageHeader (/, /pricing, /s/...) ran
// 233px past the screen on main, and Discover's own header ran past too (its nav, the Portfolio/Studios tabs, the
// search button and the location chip). Their rows now wrap. This pins that nothing in the header ends past the
// screen: no element box and no line of text (a long word overflows its box without moving the box).
// Scoped to <header> on purpose: page bodies still have known overflows at this size (LP3 report follow-ups:
// "/" band button (then "See how it works for studios", now "See how it works"), the studio page's name, artist names and review button).
for (const path of ["/", "/discover", "/pricing", "/features", "/s/tinta-alma"]) {
  test(`public header on ${path} at 320px and 200% text: nothing runs past the screen`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width: 320, height: 800 });
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await mockApiFallback(page);
    await mockPublicStudio(page);
    await page.goto(path);
    await expect(page.getByRole("navigation", { name: "Site navigation" })).toBeVisible();
    await page.waitForLoadState("networkidle");
    await expect.poll(() => page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      const past: string[] = [];
      for (const header of Array.from(document.querySelectorAll("header"))) {
        for (const el of Array.from(header.querySelectorAll("*"))) {
          const r = el.getBoundingClientRect();
          if (r.width > 0 && r.right > vw + 0.5) past.push(`${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
        }
        const walker = document.createTreeWalker(header, NodeFilter.SHOW_TEXT);
        for (let n = walker.nextNode(); n; n = walker.nextNode()) {
          const range = document.createRange();
          range.selectNodeContents(n);
          if (Array.from(range.getClientRects()).some((r) => r.right > vw + 0.5)) past.push(`text "${(n.textContent ?? "").trim().slice(0, 30)}"`);
        }
      }
      return past;
    }), { message: "something in the header runs past the screen" }).toEqual([]);
  });
}

// LP2 (2026-12-04): a fixture catalogue shaped like W2's (Free + three paid plans, ALL).
const PRICING_PLANS = [
  { name: "Free", prices: [{ interval: "Monthly", price: 0 }], yearlyMonthsFree: null, maxArtists: 1, maxAppointmentsPerMonth: 20, maxNotificationsPerMonth: 40, maxStorageGb: 1 },
  { name: "Solo", prices: [{ interval: "Monthly", price: 2000 }, { interval: "Yearly", price: 20000 }], yearlyMonthsFree: 2, maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 150, maxStorageGb: 5 },
  { name: "Studio", prices: [{ interval: "Monthly", price: 4500 }, { interval: "Yearly", price: 45000 }], yearlyMonthsFree: 2, maxArtists: 5, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 600, maxStorageGb: 20 },
  { name: "Studio Plus", prices: [{ interval: "Monthly", price: 9000 }, { interval: "Yearly", price: 90000 }], yearlyMonthsFree: 2, maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 2000, maxStorageGb: 100 },
].map((p) => ({ currency: "ALL", allowBrandingRemoval: p.name !== "Solo" && p.name !== "Free", allowMarketingCampaigns: p.name !== "Solo" && p.name !== "Free", allowApiAccess: p.name === "Studio Plus", maxLocations: null, ...p }));

// HEADER-PINNED-200 (23 Dec 2026): how much of a phone's window is left for the page between the pinned header and the
// cookie notice. At 200% text the wrapped header and the notice covered all of it; now the header lets go where it wraps.
for (const path of ["/", "/features", "/pricing", "/faq", "/discover", "/privacy"]) {
  for (const [width, height] of [[320, 568], [390, 664]] as const) {
    test(`${path} at ${width}x${height}: the header and the cookie notice leave room for the page, at 100% and 200% text`, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await mockApiFallback(page);
      await mockHomeRows(page, 3);
      await page.route("**/api/v1/public/plans", (route) =>
        route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(PRICING_PLANS) }));
      await page.goto(path);
      const notice = page.getByRole("region", { name: "Cookie consent" });
      await expect(notice).toBeVisible();
      await page.waitForLoadState("networkidle");

      // The size of the text changes on the open page: the header must notice that too, not only a new window.
      const room = async (size: string) => {
        await page.evaluate(async (value) => {
          document.documentElement.style.fontSize = value;
          window.scrollTo(0, (document.documentElement.scrollHeight - window.innerHeight) / 2);
          await new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)));
        }, size);
        return page.evaluate(() => {
          const header = document.querySelector("header")!.getBoundingClientRect();
          const bar = document.querySelector("[aria-label='Cookie consent']")?.getBoundingClientRect();
          return { scrolled: window.scrollY, height: header.height, header: Math.round(header.bottom), free: (bar?.top ?? window.innerHeight) - Math.max(0, header.bottom) };
        });
      };
      const check = async (state: string) => {
        const normal = await room("100%");
        // Far enough that a header which let go would be out of sight (the closed FAQ page is only a little over a window long).
        expect(normal.scrolled).toBeGreaterThan(normal.height);
        expect(normal.free, `100% text, notice ${state}`).toBeGreaterThanOrEqual(200);
        if (width === 390) expect(normal.header, `100% text, notice ${state}: still pinned`).toBeGreaterThan(40);
        expect((await room("200%")).free, `200% text, notice ${state}`).toBeGreaterThanOrEqual(96);
      };
      await check("open");
      await room("100%");
      await notice.getByRole("button", { name: "Got it" }).click();
      await expect(notice).toBeHidden();
      await check("closed");
    });
  }
}

// LP2 (2026-12-04): the pricing page at 320px. The paid cards sit side by side from lg and must stack below it,
// with nothing scrolling sideways, in the fixture catalogue above.

for (const period of ["Monthly", "Annual"] as const) {
  test(`/pricing at 320px (${period}): the cards stack and nothing scrolls sideways`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width: 320, height: 800 });
    await mockApiFallback(page);
    await page.route("**/api/v1/public/plans", (route) =>
      route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(PRICING_PLANS) }));
    await page.goto("/pricing");
    await expect(page.getByRole("heading", { level: 2, name: "Studio Plus" })).toBeVisible();
    if (period === "Annual") {
      await page.locator("label", { hasText: "Annual" }).click();
      await expect(page.getByRole("radio", { name: /annual/i })).toBeChecked();
    }
    const lefts = await page.evaluate(() =>
      ["Solo", "Studio", "Studio Plus"].map((name) =>
        Array.from(document.querySelectorAll("main h2")).find((h) => h.textContent === name)!.closest("section")!.getBoundingClientRect().left));
    expect(new Set(lefts.map(Math.round)).size, "the cards share one column").toBe(1);
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
      { message: "the page scrolls sideways" }).toBeLessThanOrEqual(0);
  });
}

// LP2 copy (2026-12-05): marketing's new lines on /pricing must wrap at 320px and 200% text, with and without the
// launch-offer strip: nothing in the trial card (the P8 highlight, the P16 price line, the strip) runs past the screen,
// and each P25 tagline wraps inside its own plan card. The plan cards themselves are wider than the screen at this size
// before this change (the price, e.g. "ALL 2,000" in text-3xl, can't break): an LP2 follow-up, not pinned here.
for (const withOffer of [false, true]) {
  test(`/pricing at 320px and 200% text${withOffer ? ", with an offer" : ""}: the trial card and the taglines wrap`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width: 320, height: 800 });
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await mockApiFallback(page);
    const ends = new Date(Date.now() + 30 * 86_400_000).toISOString();
    const plans = PRICING_PLANS.map((p) => (withOffer && p.name !== "Free"
      ? { ...p, offer: { percentOff: 20, endsAtUtc: ends, prices: p.prices.map((x) => ({ ...x, price: x.price * 0.8 })) } }
      : p));
    await page.route("**/api/v1/public/plans", (route) =>
      route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(plans) }));
    await page.goto("/pricing");
    await expect(page.getByText("Get your bookings out of the DMs")).toBeVisible();
    await expect(page.getByText("For larger, busier studios")).toBeVisible();
    if (withOffer) await expect(page.getByText(/Launch offer: 20% off/)).toBeVisible();
    await expect.poll(() => page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      const past: string[] = [];
      const linesOf = (root: Element) => {
        const rects: { text: string; right: number }[] = [];
        const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
        for (let n = walker.nextNode(); n; n = walker.nextNode()) {
          const range = document.createRange();
          range.selectNodeContents(n);
          for (const r of Array.from(range.getClientRects())) rects.push({ text: (n.textContent ?? "").trim().slice(0, 30), right: r.right });
        }
        return rects;
      };
      const trial = document.getElementById("pricing-trial-title")!.closest("section")!;
      if (trial.getBoundingClientRect().right > vw + 0.5) past.push("the trial card");
      for (const l of linesOf(trial)) if (l.right > vw + 0.5) past.push(`trial card text "${l.text}"`);
      // A tagline must be able to fit the width its card would have if the card fitted the screen's column (main's
      // content box minus the card's padding and border), so it never widens its card, whatever the price does.
      const main = document.querySelector("main")!;
      const ms = getComputedStyle(main);
      const column = main.clientWidth - parseFloat(ms.paddingLeft) - parseFloat(ms.paddingRight);
      for (const tagline of ["For artists working on their own", "For a small team of artists", "For larger, busier studios"]) {
        const el = Array.from(document.querySelectorAll("main p")).find((p) => p.textContent === tagline)!;
        const cs = getComputedStyle(el.closest("section")!);
        const room = column - ["paddingLeft", "paddingRight", "borderLeftWidth", "borderRightWidth"]
          .reduce((sum, k) => sum + parseFloat(cs.getPropertyValue(k.replace(/[A-Z]/g, (c) => `-${c.toLowerCase()}`))), 0);
        // Its narrowest possible width (min-content: the longest word when it wraps, the whole line when it can't).
        const before = el.style.width;
        el.style.width = "min-content";
        const narrowest = el.getBoundingClientRect().width;
        el.style.width = before;
        if (narrowest > room + 0.5) past.push(`tagline "${tagline}" can't get narrower than ${Math.round(narrowest)} > ${Math.round(room)}`);
      }
      return past;
    }), { message: "a new line runs past its box or the screen" }).toEqual([]);
  });
}

// D29 step 1 (8 Dec 2026): the cancel-and-export line on /pricing wraps at 320px, at normal and 200% text: none of its
// text lines runs past the screen, its box stays inside main's column, and at normal text the page doesn't scroll
// sideways. (At 200% the plan cards are already wider than the screen: the LP2 follow-up named above.)
for (const zoomed of [false, true]) {
  test(`/pricing at 320px${zoomed ? " and 200% text" : ""}: the cancel-and-export line wraps inside the screen`, async ({ page }) => {
    await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
    await page.setViewportSize({ width: 320, height: 800 });
    if (zoomed) {
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
      });
    }
    await mockApiFallback(page);
    await page.route("**/api/v1/public/plans", (route) =>
      route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(PRICING_PLANS.map((p) => ({ ...p, showCancelExportLine: true }))) }));
    await page.goto("/pricing");
    const line = page.getByTestId("pricing-cancel-export-line");
    await expect(line).toBeVisible();
    await expect.poll(() => page.evaluate(() => {
      const vw = document.documentElement.clientWidth;
      const el = document.querySelector<HTMLElement>("[data-testid='pricing-cancel-export-line']")!;
      const past: string[] = [];
      if (el.getBoundingClientRect().right > vw + 0.5) past.push("the line's box");
      const walker = document.createTreeWalker(el, NodeFilter.SHOW_TEXT);
      for (let n = walker.nextNode(); n; n = walker.nextNode()) {
        if (n.parentElement?.classList.contains("sr-only")) continue;
        const range = document.createRange();
        range.selectNodeContents(n);
        for (const r of Array.from(range.getClientRects())) {
          if (r.right > vw + 0.5 || r.left < -0.5) past.push(`text "${(n.textContent ?? "").trim().slice(0, 30)}"`);
        }
      }
      // It can get as narrow as main's content column (its longest word fits), so it never widens the page.
      const main = document.querySelector("main")!;
      const ms = getComputedStyle(main);
      const column = main.clientWidth - parseFloat(ms.paddingLeft) - parseFloat(ms.paddingRight);
      const before = el.style.width;
      el.style.width = "min-content";
      const narrowest = el.getBoundingClientRect().width;
      el.style.width = before;
      if (narrowest > column + 0.5) past.push(`the line can't get narrower than ${Math.round(narrowest)} > ${Math.round(column)}`);
      return past;
    }), { message: "the cancel-and-export line runs past the screen" }).toEqual([]);
    // More than one line of text at this width: it wrapped, it did not shrink or clip.
    expect(await line.evaluate((el) => el.getBoundingClientRect().height / parseFloat(getComputedStyle(el).lineHeight))).toBeGreaterThan(1.5);
    if (!zoomed) {
      await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
        { message: "the page scrolls sideways" }).toBeLessThanOrEqual(0);
    }
  });
}

// LP3 (2026-12-06): the fuller home page at 320px and 200% text, with 3 studios (the row's threshold) and 12 photos.
// Nothing in <main> runs past the screen, and the search form, a studio card and the style row can each get as narrow
// as main's content column (min-content, not "fits today": #526's card overflow, FU11, passed the second and not the
// first).
test("/ at 320px and 200% text with the rows filled: the search, a studio card and the style row reflow", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.setViewportSize({ width: 320, height: 800 });
  await page.addInitScript(() => {
    document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
  });
  await mockApiFallback(page);
  await mockHomeRows(page, 3);
  await page.goto("/");
  await expect(page.getByRole("heading", { level: 2, name: "Studios near Tirana" })).toBeVisible();
  await expect(page.getByRole("heading", { level: 2, name: "Latest work" })).toBeVisible();
  await expect.poll(() => page.evaluate(() => {
    const vw = document.documentElement.clientWidth;
    const past: string[] = Array.from(document.querySelectorAll("main *"))
      .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
      .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}" runs past the screen`);
    const main = document.querySelector("main")!;
    const ms = getComputedStyle(main);
    const column = main.clientWidth - parseFloat(ms.paddingLeft) - parseFloat(ms.paddingRight);
    const narrowest = (el: HTMLElement): number => {
      const before = el.style.width;
      el.style.width = "min-content";
      const w = el.getBoundingClientRect().width;
      el.style.width = before;
      return w;
    };
    const targets: [string, HTMLElement | null][] = [
      ["the search form", document.querySelector<HTMLElement>("main form[role=search]")],
      ["a studio card", document.querySelector<HTMLElement>('main a[href="/s/black-lotus-0"]')],
      ["the style row", document.getElementById("home-styles")?.closest("section")?.querySelector<HTMLElement>("ul") ?? null],
    ];
    for (const [name, el] of targets) {
      if (!el) { past.push(`${name} is missing`); continue; }
      const w = narrowest(el);
      if (w > column + 0.5) past.push(`${name} can't get narrower than ${Math.round(w)} > ${Math.round(column)}`);
    }
    return past;
  }), { message: "the home page doesn't reflow at 320px and 200% text" }).toEqual([]);
});

// DISCOVER-FIXES Step 5 (19 Dec 2026): Discover's whole page at 200% text, while the browser is still being asked for the
// location and once it has answered. Measured on every element box and every line of text in main, and on the picker.
async function pastTheScreen(page: Page, root: string): Promise<string[]> {
  return page.evaluate((selector) => {
    const vw = document.documentElement.clientWidth;
    const box = document.querySelector(selector)!;
    const past: string[] = [];
    for (const el of Array.from(box.querySelectorAll("*"))) {
      if (el.closest(".sr-only")) continue;
      const r = el.getBoundingClientRect();
      if (r.width > 0 && (r.right > vw + 0.5 || r.left < -0.5)) past.push(`${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
    }
    const walker = document.createTreeWalker(box, NodeFilter.SHOW_TEXT);
    for (let n = walker.nextNode(); n; n = walker.nextNode()) {
      if (n.parentElement?.closest(".sr-only")) continue;
      const range = document.createRange();
      range.selectNodeContents(n);
      if (Array.from(range.getClientRects()).some((r) => r.right > vw + 0.5)) past.push(`text "${(n.textContent ?? "").trim().slice(0, 30)}"`);
    }
    return past;
  }, root);
}

for (const width of [320, 360] as const) {
  for (const location of ["pending", "answered"] as const) {
    test(`/discover at ${width}px and 200% text, location ${location}: nothing runs past the screen`, async ({ page }) => {
      await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
      await page.setViewportSize({ width, height: 800 });
      await page.addInitScript(() => {
        document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
      });
      await page.addInitScript((answers) => {
        const getCurrentPosition = (success: PositionCallback): void => {
          if (answers) success({ coords: { latitude: 41.3275, longitude: 19.8187 } } as GeolocationPosition);
        };
        Object.defineProperty(navigator, "geolocation", { configurable: true, value: { getCurrentPosition } });
      }, location === "answered");
      await mockApiFallback(page);
      await mockHomeRows(page, 3);
      await page.route("https://nominatim.openstreetmap.org/**", (route) =>
        route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ address: { city: "Tirana" } }) }));
      await page.goto("/discover");
      const button = page.getByTestId("location-button");
      await expect(button).toHaveText(location === "answered" ? "Near Tirana · 50 km" : "Finding your location…");
      await page.waitForLoadState("networkidle");
      await expect.poll(() => pastTheScreen(page, "main"), { message: "something in main runs past the screen" }).toEqual([]);
      const box = (await button.boundingBox())!;
      expect(box.x).toBeGreaterThanOrEqual(0);
      expect(box.x + box.width).toBeLessThanOrEqual(width);

      await page.getByRole("tab", { name: "Studios" }).click();
      // The tab's own content first: an empty panel has nothing past the screen. While the location is pending the cards
      // are studios from everywhere, under a line that says so (DISCOVER-LEFTOVERS, 20 Dec 2026).
      await expect(page.getByText("Black Lotus Tattoo Collective 0")).toBeVisible();
      await expect(page.getByTestId("studios-pending-line")).toHaveCount(location === "answered" ? 0 : 1);
      await expect.poll(() => pastTheScreen(page, "main"), { message: "the Studios tab runs past the screen" }).toEqual([]);

      await button.click();
      const dialog = page.getByRole("dialog", { name: "Where should we look?" });
      await expect(dialog).toBeVisible();
      await expect.poll(() => pastTheScreen(page, '[role="dialog"]'), { message: "the picker runs past the screen" }).toEqual([]);
      // Taller than the screen at this size, so it has to scroll inside itself, to its last button and back to its first field.
      for (const end of [dialog.getByRole("button", { name: "Show results" }), dialog.getByLabel("City or town")]) {
        await end.scrollIntoViewIfNeeded();
        await expect(end).toBeInViewport({ ratio: 1 });
      }
      expect((await dialog.boundingBox())!.y, "the picker starts above the screen").toBeGreaterThanOrEqual(0);
    });
  }
}
