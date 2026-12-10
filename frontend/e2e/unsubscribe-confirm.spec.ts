import { test, expect, type Request } from "@playwright/test";
import { mockApiFallback } from "./helpers";

// UNSUB1 (RUN7, Phi 10 Dec 2026): mail scanners open every link in an email. Loading /unsubscribe must send no
// unsubscribe request; only the "Confirm unsubscribe" click does. A real browser, a real page load: what the vitest
// suite can't prove is that nothing on the full app's load path (router, providers, prefetching) sends it.

const TOKEN = "0123456789abcdef0123456789abcdef.ab+c/d+e=";

test("loading the unsubscribe page sends no unsubscribe request; the confirm click sends exactly one", async ({ page }) => {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);

  const unsubscribeRequests: Request[] = [];
  page.on("request", (request) => {
    if (request.url().includes("/api/v1/marketing/unsubscribe")) unsubscribeRequests.push(request);
  });
  await page.route("**/api/v1/marketing/unsubscribe*", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: "null" }));

  await page.goto(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);
  await expect(page.getByRole("heading", { name: "Stop marketing emails from this studio?" })).toBeVisible();
  await page.waitForLoadState("networkidle");
  expect(unsubscribeRequests, "the page must not unsubscribe on load").toHaveLength(0);

  await page.getByRole("button", { name: "Confirm unsubscribe" }).click();
  await expect(page.getByText("You've been unsubscribed")).toBeVisible();
  expect(unsubscribeRequests).toHaveLength(1);
  expect(unsubscribeRequests[0].method()).toBe("POST");
  expect(new URL(unsubscribeRequests[0].url()).searchParams.get("token")).toBe(TOKEN);
});
