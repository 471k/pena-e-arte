import { test, expect, type Page } from "@playwright/test";
import { mockApiFallback, mockHomeRows } from "./helpers";
import { collectErrors, BEACON_PATH } from "./live-public/consoleErrors";

// INK-FOLLOWUPS F3 (19 Dec 2026): the live suite's console-error collector ignores exactly one thing, a 429 from the
// traffic beacon (its public-write limit is 30 a minute per IP, and the suite on both hosts back to back can reach it).
// This runs in the normal e2e config, against the local app with the API mocked, so the filter is tested on every PR.

/** Every console error line, unfiltered: proves the line the filter must judge has really arrived. */
function rawConsoleErrors(page: Page): string[] {
  const lines: string[] = [];
  page.on("console", (msg) => { if (msg.type() === "error") lines.push(msg.text()); });
  return lines;
}

async function openHome(page: Page, beaconStatus: number): Promise<void> {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockHomeRows(page, 3);
  await page.route(`**${BEACON_PATH}`, (route) =>
    route.fulfill({ status: beaconStatus, contentType: "application/json", body: "{}" }));
}

test("a 429 from the traffic beacon is the one console error ignored", async ({ page }) => {
  const errors: string[] = collectErrors(page);
  const raw: string[] = rawConsoleErrors(page);
  await openHome(page, 429);
  await page.goto("/");
  // The browser's line for the beacon's 429 has arrived, so the filter really had something to judge.
  await expect.poll(() => raw.filter((l) => l.includes("status of 429")).length).toBeGreaterThan(0);
  await page.waitForLoadState("networkidle");
  expect(errors).toEqual([]);
});

test("a 500 from the traffic beacon still counts", async ({ page }) => {
  const errors: string[] = collectErrors(page);
  await openHome(page, 500);
  await page.goto("/");
  await expect.poll(() => errors.filter((l) => l.includes("status of 500")).length).toBe(1);
  await page.waitForLoadState("networkidle");
  expect(errors).toHaveLength(1);
});

test("a 429 from any other request still counts", async ({ page }) => {
  const errors: string[] = collectErrors(page);
  await openHome(page, 200);
  // Home's nearby-studios row: a public GET the page makes on load.
  await page.route("**/api/v1/public/studios/nearby*", (route) =>
    route.fulfill({ status: 429, contentType: "application/json", body: "{}" }));
  await page.goto("/");
  await expect.poll(() => errors.filter((l) => l.includes("status of 429")).length).toBeGreaterThan(0);
  await page.waitForLoadState("networkidle");
  expect(errors.every((l) => l.includes("status of 429"))).toBe(true);
});
