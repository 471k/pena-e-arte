import { test, expect, type Page } from "@playwright/test";
import { ARTIST_ID, ARTIST_TOKEN, CLIENT_ID, CLIENT_TOKEN, loginAs, makeJwt, mockApiFallback, OWNER_TOKEN, STUDIO_ID } from "./helpers";

// DIALOG-FOCUS (23 Dec 2026): after closing a dialog the keyboard is back where it was, on a real page of each role and for
// each of the three components: a dialog opened from a button (owner, artist), an alert opened from a menu's item (client)
// and the menu sheet (admin). useReturnFocus.test.tsx has the cases; a browser is needed for a menu that hands over.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const SIGNED_IN = /^(?!.*\/login).+/;
const MY_STUDIO = { id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", isActive: true, isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL", createdAt: "2026-01-01T00:00:00Z" };
const CLIENT = {
  id: CLIENT_ID, studioId: STUDIO_ID, firstName: "Ana", lastName: "Hoxha", email: "ana@example.com", phone: "+355691234567", createdAt: "2026-11-01T10:00:00Z",
  userId: null, artistId: ARTIST_ID, artistName: "Rafaela Costa", erasureRequestedAt: null, archivedAt: null,
};

async function start(page: Page, width = 1280) {
  await page.setViewportSize({ width, height: 900 });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json(MY_STUDIO)));
}

for (const [role, token] of [["owner", OWNER_TOKEN], ["artist", ARTIST_TOKEN]] as const) {
  test(`${role}: Escape in "Send Reminder" on a client's page goes back to its button, twice`, async ({ page }) => {
    await start(page);
    await page.route(`**/api/v1/clients/${CLIENT_ID}`, (route) => route.fulfill(json(CLIENT)));
    await page.route(`**/api/v1/clients/${CLIENT_ID}/profile`, (route) =>
      route.fulfill(json({ id: "p1", clientId: CLIENT_ID, dateOfBirth: null, allergies: null, medicalNotes: null, bodyMapLocations: [] })));
    await loginAs(page, token, "someone@tinta-alma.com", SIGNED_IN);
    await page.goto(`/clients/${CLIENT_ID}`);
    const opener = page.getByRole("button", { name: "Send Reminder" });
    for (let time = 0; time < 2; time++) {
      await opener.focus();
      await page.keyboard.press("Enter");
      // The page behind an open dialog is hidden from roles, so ask the dialog whether it has the keyboard.
      await expect(page.getByRole("dialog").locator(":focus")).toHaveCount(1);
      await page.keyboard.press("Escape");
      await expect(page.getByRole("dialog")).toBeHidden();
      await expect(opener).toBeFocused();
    }
  });
}

test("client: Escape in \"Leave studio\" goes back to the button of the menu it came from", async ({ page }) => {
  await start(page);
  await page.route("**/api/v1/auth/my-studios", (route) => route.fulfill(json([
    { studioId: STUDIO_ID, name: "Alpha Ink", slug: "alpha-ink", city: "Tirana", coverImageUrl: null, isStudioActive: true },
    { studioId: "studio-bbb", name: "Beta Art", slug: "beta-art", city: "Durrës", coverImageUrl: null, isStudioActive: true },
  ])));
  await loginAs(page, CLIENT_TOKEN, "ana@example.com", SIGNED_IN);
  await page.goto("/my-studios");
  const menu = page.getByRole("button", { name: /more options for alpha ink/i });
  await menu.focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("menuitem", { name: /leave studio/i })).toBeVisible();
  await page.getByRole("menuitem", { name: /leave studio/i }).focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("alertdialog")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("alertdialog")).toBeHidden();
  await expect(menu).toBeFocused();
});

test("admin: Escape in the menu on a phone goes back to the menu's button", async ({ page }) => {
  await start(page, 390);
  await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", SIGNED_IN);
  const menu = page.getByRole("button", { name: /open (navigation )?menu/i }).first();
  await menu.focus();
  await page.keyboard.press("Enter");
  await expect(page.getByRole("dialog")).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(page.getByRole("dialog")).toBeHidden();
  await expect(menu).toBeFocused();
});
