import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { answerOutsideRequests, CLIENT_TOKEN, mockApiFallback } from "./helpers";

// ACCOUNT-PAGES (23 Dec 2026): sign-in, sign-up and the password and email-link pages in Home's ink look. What they say
// is in the unit tests; here is what only a browser knows: sizes, edges, what moves, what is fetched and contrast.
// Both Chromium projects run this, so every check is made on a light and on a dark device.

const RESET = "/reset-password?email=ana%40example.com&token=abc";
const PAGES = [
  ["/login", "Sign in"],
  ["/client-register", "Create your client account"],
  ["/register", "Register your studio"],
  ["/forgot-password", "Reset your password"],
  [RESET, "Choose a new password"],
  ["/verify-email", "We couldn't confirm your email"],
  ["/confirm-change-email", "We couldn't change your email"],
] as const;
const SIZES = [[1440, 900], [1366, 650], [1000, 800], [768, 1024], [390, 844], [320, 640]] as const;

/** Google's script without Google: its button is 300 x 40 after a moment, and `window.__pick()` picks an account. */
const GOOGLE = `
(() => {
  let picked = () => {};
  window.__pick = () => { picked({ credential: "fake-google-id-token" }); };
  window.google = { accounts: { id: {
    initialize(options) { picked = options.callback; }, prompt() {}, disableAutoSelect() {}, cancel() {},
    renderButton(container) {
      const frame = document.createElement("iframe");
      frame.title = "Sign in with Google Button";
      frame.style.cssText = "width:0;height:0;border:0;display:block";
      container.appendChild(frame);
      setTimeout(() => { frame.style.width = "300px"; frame.style.height = "40px"; }, 200);
    },
  } } };
})();
`;

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("https://accounts.google.com/gsi/client**", (route) => route.fulfill({ status: 200, contentType: "application/javascript", body: GOOGLE }));
});

/** After several wrong passwords in a row: the longest wait. */
const TOO_SOON = {
  status: 429, code: "SIGN_IN_TOO_SOON", retryAfterSeconds: 900,
  message: "Too many wrong tries. Wait 15 minutes, then try again, or reset your password.",
};

const answer = (page: Page, path: string, status: number, body: object = {}) =>
  page.route(`**/api/v1/auth/${path}`, (route) => route.fulfill({ status, contentType: "application/json", body: JSON.stringify(body) }));

async function open(page: Page, path: string, title: string) {
  await page.goto(path);
  await expect(page.getByRole("heading", { level: 1 })).toHaveText(title);
  await page.evaluate(() => document.fonts.ready);
}

const google = (page: Page) => page.getByTestId("google-signin-button");

async function signIn(page: Page) {
  await page.getByLabel("Email").fill("ana@example.com");
  await page.getByLabel("Password", { exact: true }).fill("wrong");
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
}

for (const [path, title] of PAGES) {
  test(`${path}: nothing runs past the screen, one 65px header row, the logo and the title on one line, 44px links and buttons`, async ({ page }) => {
    await open(page, path, title);
    const wrong: string[] = [];
    for (const [width, height] of SIZES) {
      await page.setViewportSize({ width, height });
      const found = await page.evaluate(() => {
        const left = (el: Element) => el.getBoundingClientRect().left;
        const header = document.querySelector("header")!;
        const logo = Array.from(header.querySelectorAll('a[aria-label^="TattooOS"] span')).find((el) => el.getClientRects().length > 0)!;
        // A link in a sentence is as tall as its line; everything else is a target of its own.
        const small = Array.from(document.querySelectorAll<HTMLElement>("a, button"))
          .filter((el) => el.getClientRects().length > 0 && !el.closest("p, .leaflet-container") && !el.classList.contains("sr-only"))
          .filter((el) => el.getBoundingClientRect().height < 43.5)
          .map((el) => `${el.textContent?.trim().slice(0, 40) || el.ariaLabel} ${Math.round(el.getBoundingClientRect().height)}px`);
        return {
          sideways: document.documentElement.scrollWidth - document.documentElement.clientWidth,
          header: Math.round(header.getBoundingClientRect().height),
          offLine: Math.round(Math.abs(left(logo) - left(document.querySelector("h1")!))),
          small,
        };
      });
      // /register keeps its own centred column, so its title isn't under the logo.
      const asked = { sideways: 0, header: 65, offLine: path === "/register" ? found.offLine : 0, small: [] };
      if (JSON.stringify(found) !== JSON.stringify(asked)) wrong.push(`${width}px: ${JSON.stringify(found)}`);
    }
    expect(wrong).toEqual([]);
  });

  test(`${path}: axe finds nothing, wide and on a phone`, async ({ page }) => {
    await open(page, path, title);
    for (const [width, height] of [[1440, 900], [390, 844]]) {
      await page.setViewportSize({ width, height });
      await axe(page, `${width}px`);
    }
  });
}

async function axe(page: Page, label: string) {
  const { violations } = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa", "best-practice"])
    .exclude(".leaflet-container").analyze();
  expect(violations.map((v) => `${label} ${v.id}: ${v.nodes[0]?.html}`)).toEqual([]);
}

test("/login on a small laptop: the whole form is on the first screen", async ({ page }) => {
  await page.setViewportSize({ width: 1366, height: 650 });
  await open(page, "/login", "Sign in");
  await expect(page.getByRole("button", { name: "Sign in", exact: true })).toBeInViewport({ ratio: 1 });
  await expect(page.getByLabel("Email")).toBeFocused();
});

for (const [width, height] of [[1440, 900], [390, 844]] as const) {
  test(`/login at ${width}px: the fields stand still when Google's button arrives and when a message appears`, async ({ page }) => {
    await page.setViewportSize({ width, height });
    let release: () => void = () => undefined;
    const held = new Promise<void>((resolve) => { release = resolve; });
    await page.route("https://accounts.google.com/gsi/client**", async (route) => {
      await held;
      await route.fulfill({ status: 200, contentType: "application/javascript", body: GOOGLE });
    });
    // "commit": the load event waits for Google's script, which is held back.
    await page.goto("/login", { waitUntil: "commit" });
    await expect(google(page)).toHaveAttribute("data-status", "loading");
    await page.evaluate(() => document.fonts.ready);
    // Positions in the page, not in the window: a message takes the focus and may scroll.
    const places = () => page.evaluate(() => ["email", "password"].map((id) => Math.round(document.getElementById(id)!.getBoundingClientRect().top + scrollY)));
    const choices = () => page.evaluate(() => Math.round(document.querySelector("main ul")!.getBoundingClientRect().top + scrollY));
    const [fields, below] = [await places(), await choices()];

    release();
    await expect(google(page)).toHaveAttribute("data-status", "ready");
    expect(await places()).toEqual(fields);
    expect(await choices(), "what is under Google's button doesn't jump either").toBe(below);

    for (const [status, words, body] of [
      [422, "Email or password is wrong", {}],
      [429, "Too many tries", {}],
      [429, "Too many wrong tries. Wait 15 minutes", TOO_SOON],
      [500, "Something went wrong on our side", {}],
    ] as const) {
      await answer(page, "login", status, body);
      await signIn(page);
      const message = page.locator("#sign-in-message");
      await expect(message).toContainText(words);
      await expect(message).toBeFocused();
      await expect(message).toBeInViewport({ ratio: 1 });
      expect(await places(), words).toEqual(fields);
    }

    await answer(page, "oauth/login", 422, { status: 422, message: "x", code: "OAUTH_NO_ACCOUNT" });
    await page.evaluate(() => (window as unknown as { __pick: () => void }).__pick());
    await expect(page.getByText("No TattooOS account uses this Google email yet.")).toBeVisible();
    expect(await places(), "no account").toEqual(fields);
  });
}

test("the tattooed moth is fetched where it is drawn, and not below 1000px", async ({ page }) => {
  const asked: string[] = [];
  page.on("request", (request) => { if (request.url().includes("/images/home/how/")) asked.push(new URL(request.url()).pathname); });
  await page.setViewportSize({ width: 999, height: 800 });
  await open(page, "/login", "Sign in");
  await page.waitForLoadState("networkidle");
  expect(asked).toEqual([]);

  await page.setViewportSize({ width: 1000, height: 800 });
  const moth = page.locator("main img");
  await expect.poll(() => moth.evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0)).toBe(true);
  expect(asked).toEqual(["/images/home/how/shade-640.webp"]);
});

test("the typed email follows to the reset page, in the field and not in the address", async ({ page }) => {
  await answer(page, "login", 422);
  await open(page, "/login", "Sign in");
  await signIn(page);
  await page.getByRole("link", { name: "reset your password" }).click();
  await expect(page).toHaveURL(/\/forgot-password$/);
  await expect(page.getByLabel("Email")).toHaveValue("ana@example.com");
});

const STATES: ReadonlyArray<readonly [name: string, path: string, reach: (page: Page) => Promise<void>]> = [
  ["wrong password", "/login", async (page) => { await answer(page, "login", 422); await signIn(page); await expect(page.getByRole("alert")).toBeVisible(); }],
  ["too many tries", "/login", async (page) => { await answer(page, "login", 429); await signIn(page); await expect(page.getByText("Too many tries.")).toBeVisible(); }],
  ["too many wrong passwords", "/login", async (page) => { await answer(page, "login", 429, TOO_SOON); await signIn(page); await expect(page.getByRole("link", { name: "reset your password" })).toBeVisible(); }],
  ["our fault", "/login", async (page) => { await answer(page, "login", 500); await signIn(page); await expect(page.getByRole("alert")).toBeVisible(); }],
  ["no connection", "/login", async (page) => {
    await page.route("**/api/v1/auth/login", (route) => route.abort());
    await signIn(page);
    await expect(page.getByText("We can't reach TattooOS.")).toBeVisible();
  }],
  ["signing in", "/login", async (page) => {
    await page.route("**/api/v1/auth/login", () => undefined); // never answered
    await signIn(page);
    await expect(page.getByRole("button", { name: "Signing in…" })).toBeVisible();
  }],
  ["empty form", "/login", async (page) => {
    await page.getByRole("button", { name: "Sign in", exact: true }).click();
    await expect(page.getByText("Password is required")).toBeVisible();
  }],
  ["no account for that Google email", "/login", async (page) => {
    await answer(page, "oauth/login", 422, { status: 422, message: "x", code: "OAUTH_NO_ACCOUNT" });
    await expect(google(page)).toHaveAttribute("data-status", "ready");
    await page.evaluate(() => (window as unknown as { __pick: () => void }).__pick());
    await expect(page.getByRole("button", { name: "Client account" })).toBeVisible();
  }],
  ["signing in with Google", "/login", async (page) => {
    await page.route("**/api/v1/auth/oauth/login", () => undefined);
    await expect(google(page)).toHaveAttribute("data-status", "ready");
    await page.evaluate(() => (window as unknown as { __pick: () => void }).__pick());
    await expect(page.getByText("Signing in…")).toBeVisible();
  }],
  ["Caps Lock", "/login", async (page) => {
    await page.getByLabel("Password", { exact: true }).evaluate((el) => el.dispatchEvent(new KeyboardEvent("keydown", { key: "A", modifierCapsLock: true, bubbles: true })));
    await expect(page.getByText("Caps Lock is on.")).toBeVisible();
  }],
  ["password changed", "/login?reason=password_changed", async (page) => { await expect(page.getByText("Your password is changed.")).toBeVisible(); }],
  ["email taken", "/client-register", async (page) => {
    await answer(page, "register", 422, { status: 422, message: "Username 'x' is already taken." });
    await page.getByLabel("First name").fill("Ana");
    await page.getByLabel("Email").fill("ana@example.com");
    await page.getByLabel("Password", { exact: true }).fill("Passwor1");
    await page.getByLabel("Confirm password", { exact: true }).fill("Passwor1");
    await page.getByRole("button", { name: "Create account" }).click();
    await expect(page.getByText("This email already has an account.")).toBeVisible();
  }],
  ["link sent, twice", "/forgot-password", async (page) => {
    await page.getByLabel("Email").fill("ana@example.com");
    await page.getByRole("button", { name: "Send reset link" }).click();
    await page.getByRole("button", { name: "Send it again" }).click();
    await expect(page.getByText("Sent again.")).toBeVisible();
  }],
  ["old link", "/reset-password", async (page) => { await expect(page.getByRole("button", { name: "Send a new link" })).toBeVisible(); }],
];
for (const [name, path, reach] of STATES) {
  test(`${path}, ${name}, on a phone: axe finds nothing and nothing runs past the screen`, async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(path);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    await reach(page);
    await axe(page, name);
    expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0);
  });
}

test("Google blocked: the page says so and the email form works", async ({ page }) => {
  await page.route("https://accounts.google.com/gsi/client**", (route) => route.abort());
  await page.setViewportSize({ width: 390, height: 844 });
  await open(page, "/login", "Sign in");
  await expect(page.getByText("Google's button didn't load.")).toBeVisible({ timeout: 12_000 });
  await axe(page, "Google blocked");
});

// Three pinned rows and the cookie bar left 55px of a phone for the form. The sign-in in reflow-200-text.spec.ts presses
// the button with that bar open; this is the rule behind it, on both kinds of page that have the header.
for (const [path, title] of [PAGES[0], PAGES[2]]) {
  test(`${path}: the header is pinned while it is one row, and scrolls away once large text wraps it`, async ({ page }) => {
    const position = () => page.getByRole("banner", { name: "Site header" }).evaluate((el) => getComputedStyle(el).position);
    await page.setViewportSize({ width: 320, height: 800 });
    await open(page, path, title);
    expect(await position()).toBe("sticky");
    for (const width of [320, 360, 390]) {
      await page.setViewportSize({ width, height: 800 });
      await page.evaluate(() => { document.documentElement.style.fontSize = "200%"; });
      await expect.poll(position, { message: `${width}px at 200%` }).toBe("relative");
    }
  });
}

// Google sign-up for clients (step 2). The rules are in clientGoogleSignUp.test.tsx; here it runs in a browser, with the
// address, the history entry and both storages read at the end.
for (const [width, height] of [[1440, 900], [390, 844]] as const) {
  for (const from of ["/client-register", "/login"]) {
    test(`a new client signs up with Google from ${from}, ${width}px`, async ({ page }) => {
      let exists = false;
      const calls: string[] = [];
      await page.route("**/api/v1/auth/oauth/*", async (route) => {
        const call = new URL(route.request().url()).pathname.split("/").pop()!;
        calls.push(call);
        if (call === "register") {
          expect(route.request().postDataJSON()).toEqual({ provider: "google", idToken: "fake-google-id-token", role: "client" });
          exists = true;
          await route.fulfill({ status: 204 });
        } else if (exists) {
          await route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify({ accessToken: CLIENT_TOKEN, refreshToken: "r", tokenType: "Bearer" }) });
        } else {
          await route.fulfill({ status: 422, contentType: "application/json", body: JSON.stringify({ status: 422, message: "x", code: "OAUTH_NO_ACCOUNT" }) });
        }
      });
      await page.setViewportSize({ width, height });
      await open(page, from, from === "/login" ? "Sign in" : "Create your client account");
      await expect(google(page)).toHaveAttribute("data-status", "ready");
      await axe(page, `${from} before`);
      await page.evaluate(() => (window as unknown as { __pick: () => void }).__pick());
      if (from === "/login") {
        const choice = page.getByRole("button", { name: "Client account" });
        await expect(choice).toBeVisible();
        expect(calls).toEqual(["login"]);
        await axe(page, "no account");
        await choice.click();
      }
      await expect(page).toHaveURL(/\/discover$/);
      expect(calls).toEqual(["login", "register", "login"]);
      expect(await page.evaluate(() => JSON.stringify([location.href, history.state, { ...localStorage }, { ...sessionStorage }])))
        .not.toContain("fake-google-id-token");
    });
  }
}

// The usual text size doubled in the browser. /register has its own test in reflow-200-text.spec.ts.
for (const [path, title] of PAGES.filter(([p]) => p !== "/register")) {
  test(`${path} at 200% text: nothing runs past a 320 or a 360px screen, header and footer included`, async ({ page }) => {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
    await page.setViewportSize({ width: 320, height: 800 });
    await open(page, path, title);
    for (const width of [320, 360]) {
      await page.setViewportSize({ width, height: 800 });
      await expect.poll(() => page.evaluate(() => {
        const vw = document.documentElement.clientWidth;
        const past = Array.from(document.querySelectorAll("header *, main *, footer *"))
          .filter((el) => !el.closest("[data-testid='google-signin-button'] iframe") && el.tagName !== "IFRAME")
          .filter((el) => { const r = el.getBoundingClientRect(); return r.width > 0 && r.right > vw + 0.5; })
          .map((el) => `${el.tagName} "${(el.textContent ?? "").trim().slice(0, 30)}"`);
        if (document.documentElement.scrollWidth > vw) past.push("the page scrolls sideways");
        return past;
      }), { message: `${width}px` }).toEqual([]);
    }
  });
}
