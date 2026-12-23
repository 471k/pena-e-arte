import { test, expect, type Page } from "@playwright/test";
import { answerOutsideRequests, loginAs, mockApiFallback, OWNER_TOKEN } from "./helpers";

// STUDIO-PAGES step 2 (22 Dec 2026): Google and Apple hear about a visit only where people can sign in with them.

const PROVIDERS = /^https:\/\/(?:[\w-]+\.)*(?:accounts\.google\.com|appleid\.apple\.com|appleid\.cdn-apple\.com)\//;

function providerRequests(page: Page): string[] {
  const asked: string[] = [];
  page.on("request", (request) => { if (PROVIDERS.test(request.url())) asked.push(new URL(request.url()).pathname + new URL(request.url()).search); });
  return asked;
}

test.beforeEach(async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
});

for (const path of ["/", "/discover", "/features", "/pricing", "/faq", "/use/booking", "/contact", "/privacy", "/forgot-password", "/reset-password", "/verify-email"]) {
  test(`${path}: nothing is asked from Google or Apple`, async ({ page }) => {
    const asked = providerRequests(page);
    await page.goto(path);
    await expect(page.getByRole("heading", { level: 1 })).toBeVisible();
    await page.waitForLoadState("networkidle");
    expect(asked).toEqual([]);
  });
}

test("after signing in, no page asks again", async ({ page }) => {
  await loginAs(page, OWNER_TOKEN, "owner@test.com", /\/dashboard/);
  const asked = providerRequests(page);
  await page.evaluate(() => { history.pushState({}, "", "/messages"); dispatchEvent(new PopStateEvent("popstate")); });
  await expect(page.getByRole("heading", { level: 1, name: "Messages" })).toBeVisible();
  await page.waitForLoadState("networkidle");
  expect(asked).toEqual([]);
});

for (const path of ["/login", "/client-register", "/register"]) {
  test(`${path}: Google's script is asked for once, also after leaving and coming back`, async ({ page }) => {
    const asked = providerRequests(page);
    await page.goto(path);
    await expect.poll(() => asked).toEqual(["/gsi/client?hl=en"]); // hl: the button in English, whatever the browser speaks
    await page.evaluate(() => { history.pushState({}, "", "/faq"); dispatchEvent(new PopStateEvent("popstate")); });
    await expect(page.getByRole("heading", { level: 1, name: "Frequently asked questions" })).toBeVisible();
    await page.goBack();
    await expect(page.getByTestId("google-signin-button")).toBeAttached();
    expect(asked).toEqual(["/gsi/client?hl=en"]);
  });
}
