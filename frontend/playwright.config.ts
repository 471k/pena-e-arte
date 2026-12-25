import { defineConfig, devices } from "@playwright/test";

/**
 * E2E tests run against the Vite dev server (frontend only).
 * API calls are intercepted via Playwright route mocking — the .NET backend
 * does not need to be running during the e2e suite.
 *
 * To run against a live backend, set PLAYWRIGHT_BASE_URL=http://localhost:5173
 * and ensure `dotnet run --project Pena_e_Arte.API` is running on port 5078.
 */
const AD_COOKIES_SPEC = "**/ad-cookies.spec.ts";
/** The same app as a build with Meta's pixel (META-PIXEL), which every other test runs without. The id is made up. */
const AD_COOKIES_URL = "http://localhost:5174";
const NOT_IN_THIS_RUN: string[] = ["**/staging-admin/**", "**/live-public/**"];

export default defineConfig({
  testDir: "./e2e",
  // STAGING-TEST-ADMIN: e2e/staging-admin/ runs only through playwright.staging.config.ts (the manual "Staging admin
  // checks" workflow), against the real staging site. CI's normal run must never touch staging.
  // REDESIGN-INK P1.6: e2e/live-public/ likewise runs only through playwright.live.config.ts, against a deployed site.
  // A project's own testIgnore replaces this one, so the four below repeat it.
  testIgnore: NOT_IN_THIS_RUN,
  fullyParallel: false,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 2 : 0,
  workers: 1,
  // CI keeps the html report too (never opened), so a failure or a flake leaves something to read besides
  // the one-line annotations the github reporter prints.
  reporter: process.env.CI ? [["github"], ["html", { open: "never" }]] : "html",
  use: {
    baseURL: process.env.PLAYWRIGHT_BASE_URL ?? "http://localhost:5173",
    // CI traces the FIRST attempt and keeps it only if that attempt failed. "on-first-retry" traced the retry,
    // which for a flaky test is the attempt that passed, so the failure itself was never recorded (the
    // owner-phone-navigation tour test, flaky since #415, had no trace to read).
    trace: process.env.CI ? "retain-on-first-failure" : "on-first-retry",
    screenshot: "only-on-failure",
  },
  // Two full projects, not one — on Device (the default Theme choice, OWNER-DASHBOARD 3.1) this app renders
  // from `prefers-color-scheme` (see index.css), and Playwright's own default
  // color scheme is "light". A single "chromium" project here previously meant every
  // e2e run — locally and in CI — silently only ever exercised the light-mode styles;
  // the entire dark theme (most of this app's real-world traffic, since Chromium/most
  // OSes commonly default to dark) had zero coverage. That gap is exactly how a real
  // bug (an earlier version of index.css's dark-mode `@theme` block using a construct
  // Tailwind v4 silently collapses to unconditional, i.e. "dark for every visitor
  // regardless of preference") went undetected until axe-core's contrast checks were
  // added and happened to be run once under a real dark render. Two projects means
  // both states are covered on every run from now on, in CI included.
  projects: [
    {
      name: "chromium-light",
      testIgnore: [...NOT_IN_THIS_RUN, AD_COOKIES_SPEC],
      use: { ...devices["Desktop Chrome"], colorScheme: "light" },
    },
    {
      name: "chromium-dark",
      testIgnore: [...NOT_IN_THIS_RUN, AD_COOKIES_SPEC],
      use: { ...devices["Desktop Chrome"], colorScheme: "dark" },
    },
    // One project: the spec sets light and dark itself, where colours matter.
    {
      name: "ad-cookies",
      testMatch: AD_COOKIES_SPEC,
      use: { ...devices["Desktop Chrome"], baseURL: AD_COOKIES_URL },
    },
    // Firefox (Playwright's Gecko build, a real engine, not an emulation): the slice 9 matrix's Firefox row.
    // Light and dark for the same reason as Chromium above: the public pages render from
    // `prefers-color-scheme`, and axe's contrast checks differ between the two.
    // Opt-in, so CI (which installs Chromium only and runs every listed project) is unchanged:
    //   corepack pnpm exec playwright install firefox
    //   PLAYWRIGHT_FIREFOX=1 corepack pnpm exec playwright test --project=firefox-light --project=firefox-dark
    ...(process.env.PLAYWRIGHT_FIREFOX
      ? [
          {
            name: "firefox-light",
            testIgnore: [...NOT_IN_THIS_RUN, AD_COOKIES_SPEC],
            use: { ...devices["Desktop Firefox"], colorScheme: "light" as const },
          },
          {
            name: "firefox-dark",
            testIgnore: [...NOT_IN_THIS_RUN, AD_COOKIES_SPEC],
            use: { ...devices["Desktop Firefox"], colorScheme: "dark" as const },
          },
        ]
      : []),
  ],
  webServer: [
    {
      command: "pnpm dev",
      url: "http://localhost:5173",
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      stdout: "pipe",
      stderr: "pipe",
    },
    {
      command: "node node_modules/vite/bin/vite.js --port 5174 --strictPort",
      url: AD_COOKIES_URL,
      env: { VITE_META_PIXEL_ID: "000000000000000", VITE_CACHE_DIR: "node_modules/.vite-ad-cookies" },
      reuseExistingServer: !process.env.CI,
      timeout: 120_000,
      stdout: "pipe",
      stderr: "pipe",
    },
  ],
});
