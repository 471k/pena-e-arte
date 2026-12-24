import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import path from "node:path";
import { gzipSync } from "node:zlib";
import { build, preview, type PreviewServer, type Rolldown } from "vite";
import AxeBuilder from "@axe-core/playwright";
import { test, expect, type Page, type Response } from "@playwright/test";
import { answerOutsideRequests, loginAs, mockApiFallback, OWNER_TOKEN } from "./helpers";

// PAGES-ON-DEMAND (20 Dec 2026): each page's code is fetched when the page is opened. This spec builds the app and
// serves that build: the dev server has no chunks to count, and Vite reports a missing chunk (`vite:preloadError`)
// only in a build. The other specs keep using the dev server.

/** The JS that `/` may fetch, Discover's prefetch included, gzipped. Measured on 22 Dec 2026 (354,807), plus 10%. */
const HOME_JS_LIMIT_BYTES = 391_000;

const PORT = 4183;
const ORIGIN = `http://localhost:${PORT}`;
const DISCOVER_CHUNK = /\/assets\/DiscoverPage-[^/]+\.js$/;
const DASHBOARD_CHUNK = /\/assets\/DashboardPage-[^/]+\.js$/;

// The service worker answers from its own cache, out of reach of page.route.
test.use({ baseURL: ORIGIN, serviceWorkers: "block" });

let outDir: string;
let server: PreviewServer;
let chunks: Rolldown.OutputChunk[];

test.beforeAll(async () => {
  test.setTimeout(120_000);
  outDir = mkdtempSync(path.join(tmpdir(), "tattooos-build-"));
  const built = (await build({ logLevel: "error", build: { outDir, emptyOutDir: true } })) as Rolldown.RolldownOutput;
  chunks = built.output.filter((file) => file.type === "chunk");
  server = await preview({ logLevel: "error", build: { outDir }, preview: { port: PORT, strictPort: true, proxy: {} } });
});

test.afterAll(async () => {
  await server?.close();
  rmSync(outDir, { recursive: true, force: true });
});

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
});

/** Holds a file back until the test lets it through: a slow connection, without the luck of one. */
async function hold(page: Page, url: RegExp): Promise<() => void> {
  let release: () => void = () => undefined;
  const released = new Promise<void>((resolve) => { release = resolve; });
  await page.route(url, async (route) => { await released; await route.continue(); });
  return release;
}

/** Every page load of the tab (not the router's own navigations). */
function countPageLoads(page: Page): () => number {
  let loads = 0;
  page.on("request", (request) => { if (request.isNavigationRequest() && request.frame() === page.mainFrame()) loads += 1; });
  return () => loads;
}

function collectErrors(page: Page): string[] {
  const errors: string[] = [];
  page.on("console", (message) => { if (message.type() === "error") errors.push(message.text()); });
  page.on("pageerror", (error) => errors.push(error.message));
  return errors;
}

const discoverLink = (page: Page) => page.getByRole("banner").getByRole("link", { name: "Discover" });
const loadingPage = (page: Page) => page.getByRole("status").filter({ hasText: "Loading page…" });
const loadingBar = (page: Page) => page.getByTestId("navigation-progress");
const newVersion = (page: Page) => page.getByRole("heading", { name: "A new version of TattooOS is out." });

/** The entry and every file it can't start without. */
function firstScript(): Set<string> {
  const first = new Set<string>();
  const add = (fileName: string): void => {
    if (first.has(fileName)) return;
    first.add(fileName);
    chunks.find((chunk) => chunk.fileName === fileName)?.imports.forEach(add);
  };
  add(chunks.find((chunk) => chunk.isEntry)!.fileName);
  return first;
}

test("the first script carries two pages: Home and Page not found", () => {
  const first = firstScript();
  const pages = chunks.filter((chunk) => first.has(chunk.fileName))
    .flatMap((chunk) => chunk.moduleIds)
    .filter((id) => /\/src\/features\/.+Page\.tsx$/.test(id.replaceAll("\\", "/")))
    .map((id) => path.basename(id));
  expect(pages.sort(), "a page is imported the usual way somewhere in the shell, or through a feature's index.ts")
    .toEqual(["HomePage.tsx", "NotFoundPage.tsx"]);
});

// HELP-TEXT-ON-DEMAND (21 Dec 2026): the Help articles and FAQ (about 88 KB gzipped) load when Help is opened, through
// loadHelpContent. Two article titles that appear nowhere else in the app stand for the whole text.
test("the first script carries no Help text", () => {
  const first = firstScript();
  const helpTitles = ["Come back to a booking request you started", "Activate a subscription paid in cash or by bank transfer"];
  for (const chunk of chunks.filter((c) => first.has(c.fileName))) {
    for (const title of helpTitles) {
      expect(chunk.code.includes(title), `${chunk.fileName} carries "${title}": helpContent.ts is imported statically`).toBe(false);
    }
  }
  const help = chunks.find((chunk) => chunk.moduleIds.some((id) => id.replaceAll("\\", "/").endsWith("/src/features/help/helpContent.ts")));
  expect(help, "helpContent.ts has its own chunk").toBeDefined();
  expect(help!.code).toContain(helpTitles[0]);
});

// SUPPORT-ASSISTANT 16.1: only the help button is in the first script. Its window comes when someone asks for it.
test("the first script carries the help button, not its window", () => {
  const first = firstScript();
  const chunkOf = (name: string) => chunks.find((chunk) =>
    chunk.moduleIds.some((id) => id.replaceAll("\\", "/").endsWith(`/src/features/support/components/${name}.tsx`)));
  expect(first.has(chunkOf("AssistantHost")!.fileName)).toBe(true);
  for (const name of ["AssistantWindow", "HelpHome", "AssistantChat", "AnswerBlocks"]) {
    expect(chunkOf(name), `${name} is in the build`).toBeDefined();
    expect(first.has(chunkOf(name)!.fileName), `${name} is imported statically`).toBe(false);
  }
});

test("the home page fetches its own code and Discover's, and no page behind a sign-in", async ({ page }) => {
  const scripts: Response[] = [];
  page.on("response", (response) => { if (/\/assets\/[^/]+\.js$/.test(response.url())) scripts.push(response); });
  const prefetched = page.waitForResponse(DISCOVER_CHUNK);
  await page.goto("/");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
  await prefetched;
  await page.waitForLoadState("networkidle");

  const names = scripts.map((response) => response.url().replace(`${ORIGIN}/assets/`, ""));
  expect(names.filter((name) => /Admin|Platform|Dashboard|Billing|Schedule/i.test(name))).toEqual([]);
  const sizes = await Promise.all(scripts.map(async (response) => gzipSync(await response.body()).length));
  const total = sizes.reduce((sum, size) => sum + size, 0);
  expect(total, names.map((name, i) => `${name} ${sizes[i]}`).join("\n")).toBeLessThan(HOME_JS_LIMIT_BYTES);
});

test("from Home to Discover: Home stays, the loading bar shows, then Discover", async ({ page }) => {
  const release = await hold(page, DISCOVER_CHUNK);
  await page.goto("/");
  const home = page.getByRole("heading", { level: 1 });
  const title = await home.innerText();
  await discoverLink(page).click();

  await expect(loadingPage(page)).toBeAttached();
  await expect(loadingBar(page)).toBeVisible();
  expect((await loadingBar(page).boundingBox())!.height).toBe(3);
  await expect(home).toHaveText(title);
  await expect(page).toHaveURL(`${ORIGIN}/`);

  release();
  await expect(page).toHaveURL(/\/discover$/);
  await expect(page.getByRole("tab", { name: /studios/i })).toBeVisible();
  await expect(loadingPage(page)).toHaveCount(0);
  await expect(loadingBar(page)).toHaveCount(0);
});

test("with reduced motion the loading bar is there and doesn't move", async ({ page }) => {
  await page.emulateMedia({ reducedMotion: "reduce" });
  await hold(page, DISCOVER_CHUNK);
  await page.goto("/");
  await discoverLink(page).click();
  await expect(loadingBar(page)).toBeVisible();
  await expect(loadingBar(page)).toHaveCSS("animation-name", "none");
});

test("signing in opens the owner's dashboard, with the loading bar while its code arrives", async ({ page }) => {
  const release = await hold(page, DASHBOARD_CHUNK);
  await page.goto("/login");
  const signedIn = loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard$/);
  await expect(loadingPage(page)).toBeAttached();
  await expect(page.getByRole("button", { name: /sign in|signing in/i }).first()).toBeVisible();
  release();
  await signedIn;
  await expect(page.getByRole("main").getByRole("heading").first()).toBeVisible();
  await expect(loadingPage(page)).toHaveCount(0);
});

test("signing in fetches the role's first page, also when another page is opened first", async ({ page }) => {
  await page.goto("/schedule");
  await expect(page).toHaveURL(/\/login\?redirect=/);
  const prefetched = page.waitForRequest(DASHBOARD_CHUNK);
  await page.route("**/api/v1/auth/login", (route) => route.fulfill({
    status: 200, contentType: "application/json", body: JSON.stringify({ accessToken: OWNER_TOKEN, tokenType: "Bearer" }),
  }));
  await page.getByLabel("Email").fill("owner@tinta-alma.com");
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page).toHaveURL(/\/schedule$/);
  await prefetched;
});

test("a link straight to a page opens it, with no error, signed out and signed in", async ({ page }) => {
  const errors = collectErrors(page);
  await page.goto("/pricing");
  await expect(page.getByRole("heading", { level: 1 })).toBeVisible();

  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /\/dashboard$/);
  await page.goto("/dashboard");
  await expect(page.getByRole("main").getByRole("heading").first()).toBeVisible();
  expect(errors).toEqual([]);
});

test("a slow first load shows Loading… on the page's own background, not a white page", async ({ page }) => {
  const release = await hold(page, DISCOVER_CHUNK);
  await page.goto("/discover", { waitUntil: "commit" });
  const fallback = page.getByTestId("page-fallback");
  await expect(fallback).toHaveText("Loading…");
  const before = await page.evaluate(() => {
    const scope = document.querySelector("[data-theme='public-ink']")!;
    const probe = document.createElement("div");
    probe.className = "bg-background";
    scope.append(probe);
    const ink = getComputedStyle(probe).backgroundColor;
    probe.remove();
    return { ink, shown: getComputedStyle(scope.querySelector("[data-testid='page-fallback']")!).backgroundColor };
  });
  expect(before.shown).toBe(before.ink);
  const box = (await fallback.boundingBox())!;
  expect(box.height).toBeGreaterThanOrEqual(page.viewportSize()!.height);

  release();
  await expect(page.getByRole("tab", { name: /studios/i })).toBeVisible();
  await expect(fallback).toHaveCount(0);
});

test.describe("a deploy has replaced the files this tab expects", () => {
  const gone = { status: 404, contentType: "text/html", body: "Not found" };

  test("the tab loads the new version once, on the page that was asked for", async ({ page }) => {
    const pageLoads = countPageLoads(page);
    await page.route(DISCOVER_CHUNK, (route) => route.fulfill(gone));
    await page.goto("/");
    // The prefetch fails first: nobody asked for that page, so nothing may happen to the open one.
    await page.waitForResponse(DISCOVER_CHUNK);
    await page.waitForLoadState("networkidle");
    expect(pageLoads()).toBe(1);

    // The reload is what brings the new files.
    await page.route("**/discover", async (route) => {
      await page.unroute(DISCOVER_CHUNK);
      await route.continue();
    });
    await discoverLink(page).click();
    await expect(page.getByRole("tab", { name: /studios/i })).toBeVisible();
    await expect(page).toHaveURL(/\/discover$/);
    expect(pageLoads()).toBe(2);
    await expect(newVersion(page)).toHaveCount(0);
  });

  test("when the file stays away, the tab says so and doesn't reload for ever", async ({ page }) => {
    const pageLoads = countPageLoads(page);
    await page.route(DISCOVER_CHUNK, (route) => route.fulfill(gone));
    await page.goto("/");
    await discoverLink(page).click();
    await expect(newVersion(page)).toBeVisible();
    await page.waitForLoadState("networkidle");
    expect(pageLoads()).toBe(2);
    const { violations } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze();
    expect(violations).toEqual([]);

    await page.unroute(DISCOVER_CHUNK);
    await page.getByRole("button", { name: "Reload" }).click();
    await expect(page.getByRole("tab", { name: /studios/i })).toBeVisible();
    expect(pageLoads()).toBe(3);
  });
});
