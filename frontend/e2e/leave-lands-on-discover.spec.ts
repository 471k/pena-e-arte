import { test, expect, type Page } from "@playwright/test";
import { makeJwt, mockApiFallback, CLIENT_ID } from "./helpers";

// LEAVE-LANDS-ON-DISCOVER (21 Dec 2026): deleting an account, or leaving the studio a client is signed in to, ends on
// Discover. Both used to end on /login?redirect=…: the sign-out was drawn on the page being left, before the move to
// Discover (whose code loads on demand), and that page's role guard sent the visitor to sign-in. Fake data throughout.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const tokenFor = (studioId: string): string => makeJwt("client", "user-id-client", "ana@example.com", studioId);

/** Every address the page shows since it was loaded, the router's own moves included. */
async function recordAddresses(page: Page): Promise<() => Promise<string[]>> {
  await page.addInitScript(() => {
    const seen: string[] = [location.pathname + location.search];
    (window as unknown as { __addresses: string[] }).__addresses = seen;
    for (const name of ["pushState", "replaceState"] as const) {
      const original = history[name].bind(history);
      history[name] = (data: unknown, unused: string, url?: string | URL | null) => {
        original(data, unused, url);
        seen.push(location.pathname + location.search);
      };
    }
  });
  return () => page.evaluate(() => (window as unknown as { __addresses: string[] }).__addresses);
}

async function signIn(page: Page) {
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  // A new client's first-visit tour would cover the page.
  await page.route("**/api/v1/onboarding/tour-status", (r) => r.fulfill(json({ hasCompletedTour: true })));
  await page.route("**/api/v1/auth/login", (r) => r.fulfill(json({ accessToken: tokenFor("studio-aaa"), refreshToken: "rt-1", tokenType: "Bearer" })));
  await page.route("**/api/v1/auth/refresh", (r) => r.fulfill(json({ accessToken: tokenFor("studio-bbb"), refreshToken: "rt-2", tokenType: "Bearer" })));
  await page.route("**/api/v1/auth/my-studios", (r) => r.fulfill(json([
    { studioId: "studio-aaa", name: "Alpha Ink", slug: "alpha-ink", city: "Tirana", coverImageUrl: null, isStudioActive: true },
    { studioId: "studio-bbb", name: "Beta Art", slug: "beta-art", city: "Durrës", coverImageUrl: null, isStudioActive: true },
  ])));
  await page.route("**/api/v1/auth/my-studios/studio-aaa", (r) =>
    r.request().method() === "DELETE" ? r.fulfill(json({ isLeavingActiveTenant: true })) : r.fallback());
  await page.route("**/api/v1/clients/me", (r) => r.fulfill(json({ id: CLIENT_ID, firstName: "Ana", lastName: "Silva", email: "ana@example.com" })));
  await page.route("**/api/v1/clients/me/profile", (r) => r.fulfill(json({
    id: "profile-1", clientId: CLIENT_ID, studioId: "studio-aaa", dateOfBirth: null, medicalNotes: null, allergies: null,
    bodyMapLocations: [], updatedAt: "2026-12-01T10:00:00Z", allowCrossTenantRead: false,
  })));
  await page.route("**/api/v1/clients/me/erase-data", (r) => r.fulfill({ status: 204, body: "" }));
  await page.goto("/login");
  await page.getByLabel("Email").fill("ana@example.com");
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page).toHaveURL(/\/my-appointments/, { timeout: 10_000 });
}

test("leaving the active studio ends on Discover, still signed in", async ({ page }) => {
  const addresses = await recordAddresses(page);
  await signIn(page);
  await page.goto("/my-studios");
  await expect(page.getByText("Alpha Ink")).toBeVisible();

  await page.getByRole("button", { name: /more options for alpha ink/i }).click();
  await page.getByRole("menuitem", { name: /leave studio/i }).click();
  await page.getByRole("button", { name: /^leave studio$/i }).click();

  await expect(page).toHaveURL(/\/discover$/);
  await expect.poll(() => page.evaluate(() => localStorage.getItem("auth_refresh_token") ?? sessionStorage.getItem("auth_refresh_token"))).toBe("rt-2");
  expect((await addresses()).filter((a) => a.startsWith("/login"))).toEqual([]);
});

test("deleting an account ends on Discover, signed out", async ({ page }) => {
  const addresses = await recordAddresses(page);
  await signIn(page);
  await page.goto("/clients/me");
  await page.getByRole("tab", { name: /sharing/i }).click();
  await page.getByRole("button", { name: /^delete my account$/i }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByLabel(/type .* to confirm/i).fill("DELETE");
  await dialog.getByRole("button", { name: /delete my account/i }).click();

  await expect(page).toHaveURL(/\/discover$/);
  await expect.poll(() => page.evaluate(() => localStorage.getItem("auth_token") ?? sessionStorage.getItem("auth_token"))).toBeNull();
  // Since the page was loaded, the router never showed the sign-in page.
  expect((await addresses()).filter((a) => a.startsWith("/login"))).toEqual([]);
});
