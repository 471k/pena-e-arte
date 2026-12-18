import { defineConfig, devices } from "@playwright/test";

/**
 * REDESIGN-INK P1.6 (18 Dec 2026): the live smoke suite. It reads the PUBLIC pages of a deployed site, signed out and
 * read-only (no sign-up, no booking, no form that writes), after each merge's deploy:
 *
 *   PLAYWRIGHT_BASE_URL=https://tattooos.co node node_modules/@playwright/test/cli.js test -c playwright.live.config.ts
 *
 * No web server and no mocks: the real site. The default playwright.config.ts ignores e2e/live-public/**, so CI's
 * normal e2e run never reaches a hosted site. Each spec runs twice, with the device set to light and to dark, because
 * the ink pages must look the same in both (decision D2).
 */
const baseURL: string | undefined = process.env.PLAYWRIGHT_BASE_URL?.replace(/\/+$/, "");
if (!baseURL) throw new Error("Set PLAYWRIGHT_BASE_URL to the site to check, e.g. https://tattooos.co");

export default defineConfig({
  testDir: "./e2e/live-public",
  fullyParallel: false,
  workers: 1,
  retries: 1,
  forbidOnly: true,
  timeout: 60_000,
  outputDir: "test-results/live-public",
  reporter: [["list"]],
  use: {
    baseURL,
    trace: "off",
    video: "off",
    screenshot: "only-on-failure",
  },
  projects: [
    { name: "live-light", use: { ...devices["Desktop Chrome"], colorScheme: "light" } },
    { name: "live-dark", use: { ...devices["Desktop Chrome"], colorScheme: "dark" } },
    // REDESIGN-INK-RELAND: a 390x844 touch phone for the tests tagged @phone (the search clicks, done as taps).
    {
      name: "live-phone-light",
      grep: /@phone/,
      use: { ...devices["Desktop Chrome"], viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, colorScheme: "light" },
    },
    {
      name: "live-phone-dark",
      grep: /@phone/,
      use: { ...devices["Desktop Chrome"], viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, colorScheme: "dark" },
    },
  ],
});
