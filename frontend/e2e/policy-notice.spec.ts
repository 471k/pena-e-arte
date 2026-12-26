import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, CLIENT_TOKEN, answerOutsideRequests, loginAs, makeJwt, mockApiFallback } from "./helpers";

// PRIVACY-NOTICE (24 Dec 2026): the bar that says our Privacy Policy changes, and the admin's page about it. What a real
// browser decides: that closing it lasts over a reload, that both fit a small phone with large text, and axe (this suite
// runs in both schemes). Who sees what, and when, are the unit and integration tests' part.

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const NOTICE = {
  key: "privacy-2027-01", effectiveDate: "2027-01-05", // gitleaks:allow
  message: "Our Privacy Policy changes on 5 January 2027. It now covers support requests and their pictures. We’ll also ask before using Meta’s ad cookies, and they stay off unless you allow them.",
};
const PROGRESS = {
  key: NOTICE.key, effectiveDate: "2027-01-20", emailDeadlineUtc: "2027-01-12T23:00:00Z", emailsEnabled: true, openAccounts: 1241,
  sent: 980, waiting: 259, failed: 2, givenUp: 0, notNeeded: 14, dismissed: 311, firstSentAt: "2026-12-28T10:08:00Z",
  lastSentAt: "2026-12-30T23:18:00Z", maxEmailsPerDay: 40, earliestEffectiveDate: "2027-02-06", state: "Incomplete",
};

/** A server that remembers whether this person closed the notice. */
async function prepare(page: Page, { text200 = false } = {}): Promise<{ closed: unknown[] }> {
  const server: { closed: unknown[] } = { closed: [] };
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json({
    id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19, showPlatformBranding: true,
    allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false, isPublished: true, timezone: "Europe/Tirane",
    countryCode: "AL", currency: "ALL", trialExpiresAt: null, createdAt: "2026-01-10T09:00:00Z",
  })));
  await page.route("**/api/v1/policy-notice", (route) =>
    route.fulfill(server.closed.length > 0 ? { status: 204 } : json(NOTICE)));
  await page.route("**/api/v1/policy-notice/dismiss", (route) => {
    server.closed.push(route.request().postDataJSON());
    return route.fulfill({ status: 204 });
  });
  await page.route("**/api/v1/platform/policy-notices", (route) => route.fulfill(json(PROGRESS)));
  return server;
}

const bar = (page: Page) => page.locator("[data-policy-notice]");
const scan = async (page: Page, what: string, part: string): Promise<void> => {
  const { violations } = await new AxeBuilder({ page }).include(part).withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
};
/** What runs past the screen's right side. */
const tooWide = (page: Page, part: string): Promise<string[]> => page.locator(part).evaluate((root) =>
  Array.from(root.querySelectorAll("*"))
    .filter((e) => e.getBoundingClientRect().right > innerWidth + 1)
    .map((e) => `${e.tagName} ${e.textContent?.slice(0, 40)}: ${e.className}`.slice(0, 160)));

const SCREENS = [
  { name: "on a computer", size: { width: 1280, height: 800 }, text200: false },
  { name: "on a phone", size: { width: 390, height: 844 }, text200: false },
  { name: "on a small phone with text at 200%", size: { width: 320, height: 720 }, text200: true },
] as const;
const PEOPLE = [
  { who: "an owner", token: OWNER_TOKEN, email: "owner@tinta-alma.com" },
  { who: "a client", token: CLIENT_TOKEN, email: "ana@example.com" },
] as const;

for (const { name, size, text200 } of SCREENS) {
  for (const { who, token, email } of PEOPLE) {
    test(`${who} reads the notice, closes it, and it stays closed after a reload ${name}`, async ({ page }) => {
      await page.setViewportSize(size);
      const server = await prepare(page, { text200 });
      await loginAs(page, token, email, /^(?!.*\/login).+/);
      await expect(bar(page)).toContainText(NOTICE.message);
      expect(await tooWide(page, "[data-policy-notice]")).toEqual([]);
      // Two changes make two lines more on a small phone: the page has to start under the bar, however tall that is.
      await expect.poll(() => page.evaluate(() => {
        const notice: DOMRect = document.querySelector("[data-policy-notice]")!.getBoundingClientRect();
        const published: number = parseFloat(document.documentElement.style.getPropertyValue("--policy-notice-h"));
        const header: DOMRect = document.querySelector("header[data-pinned-shell]")!.getBoundingClientRect();
        return { published: Math.abs(published - notice.height) <= 1, headerBelow: Math.abs(header.top - notice.bottom) <= 1 };
      }), "the page starts right below the bar").toEqual({ published: true, headerBelow: true });
      await scan(page, "the bar", "[data-policy-notice]");

      const gotIt = bar(page).getByRole("button", { name: "Got it" });
      const box = await gotIt.boundingBox();
      expect(box!.height, "a finger's width (WCAG 2.5.8 asks for 24, our own rule for 44)").toBeGreaterThanOrEqual(44);
      await gotIt.focus();
      await page.keyboard.press("Enter");
      await expect(bar(page)).toBeHidden();
      await expect.poll(() => server.closed).toEqual([{ key: NOTICE.key }]);

      const asked = page.waitForResponse("**/api/v1/policy-notice");
      await page.reload();
      expect((await asked).status()).toBe(204);
      await expect(page.locator("#main-content")).toBeVisible();
      await expect(bar(page)).toBeHidden();
    });
  }

  test(`the admin's page about the notice fits and passes axe ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { text200 });
    server.closed.push("before"); // the admin closed their own notice earlier: this is about the page
    await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
    await page.goto("/platform/policy-notices");
    await expect(page.getByRole("alert")).toContainText("261 accounts didn't get the email before the deadline.");
    expect(await tooWide(page, "main")).toEqual([]);
    await scan(page, "the admin's page", "main");
  });

  // NOTICE-SEND-AGAIN: the button, its question and the answer.
  test(`the admin sends the email again to accounts that used up their tries ${name}`, async ({ page }, info) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { text200 });
    server.closed.push("before");
    let progress = { ...PROGRESS, state: "Sending", failed: 3, givenUp: 3 };
    let asked = 0;
    await page.route("**/api/v1/platform/policy-notices", (route) => route.fulfill(json(progress)));
    await page.route("**/api/v1/platform/policy-notices/send-again", (route) => {
      asked++;
      progress = { ...progress, failed: 0, givenUp: 0, waiting: 262 };
      return route.fulfill(json({ accounts: 3 }));
    });
    await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
    await page.goto("/platform/policy-notices");

    const button = page.getByRole("button", { name: "Send again" });
    await expect(page.getByText("3 accounts used up their three tries.")).toBeVisible();
    expect(await tooWide(page, "main")).toEqual([]);
    await scan(page, "the page with the button", "main");
    await page.screenshot({ path: info.outputPath("send-again-page.png") });

    await button.focus();
    await page.keyboard.press("Enter");
    const dialog = page.getByRole("alertdialog", { name: "Send the email again to 3 accounts?" });
    await expect(dialog).toBeVisible();
    await dialog.evaluate((el) => Promise.all(el.getAnimations().map((a) => a.finished)));
    const box = (await dialog.boundingBox())!;
    expect([box.x >= 0, box.y >= 0, box.x + box.width <= size.width, box.y + box.height <= size.height], "the question fits").toEqual([true, true, true, true]);
    await scan(page, "the question", "[role='alertdialog']");
    await page.screenshot({ path: info.outputPath("send-again-question.png") });
    await page.keyboard.press("Escape");
    await expect(button).toBeFocused();
    expect(asked).toBe(0);

    await button.click();
    await dialog.getByRole("button", { name: "Send again" }).click();
    await expect(page.getByText("3 accounts will be tried again.")).toBeVisible();
    await expect(button).toBeHidden();
    expect(asked).toBe(1);
    await expect(page.getByRole("status").filter({ hasText: "will be tried again" })).toBeFocused();
    await scan(page, "the answer", "main");
  });
}
