import { test, expect, type Locator, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, answerOutsideRequests, loginAs, mockApiFallback, mockPublicStudio } from "./helpers";

// SUPPORT-ASSISTANT 17.1 (24 Dec 2026): a request to a person, in the help window. What a real layout and a real browser
// decide: the dot on the round button, that the form fits a small phone with large text, axe, and the way from the dot to the
// answer. Who may be asked and what is sent are the unit tests' part (SupportRequestForm, GuestRequestForm, AssistantHost).

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const DESKTOP = { width: 1280, height: 800 };
const PHONE = { width: 390, height: 844 };
const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};
const REQUEST = {
  id: "1a2b3c4d-0000-4000-8000-000000000000", type: "SupportRequest", title: "The calendar shows the wrong week", status: "Reviewing",
  body: "The calendar shows the wrong week.", studioName: "Tinta & Alma", submitterRole: "owner", createdAt: "2026-12-20T10:00:00Z",
  resolvedAt: null, routedTo: "PlatformAdmin", hasNewAnswer: true,
};
const ANSWER = {
  id: "m1", feedbackReportId: REQUEST.id, authorUserId: "someone-else", authorRole: "admin", body: "Fixed. Can you check it again?",
  createdAt: "2026-12-21T10:00:00Z",
};

interface Server { read: string[]; sent: unknown[] }
async function prepare(page: Page, { requests = [] as object[], text200 = false, guestForm = false } = {}): Promise<Server> {
  const server: Server = { read: [], sent: [] };
  let waiting: number = requests.length;
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  if (text200) {
    await page.addInitScript(() => {
      document.addEventListener("DOMContentLoaded", () => { document.documentElement.style.fontSize = "200%"; });
    });
  }
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json(STUDIO)));
  await mockPublicStudio(page);
  await page.route(/\/api\/v1\/support\/(guest\/)?config$/, (route) =>
    route.fulfill(json({ assistantEnabled: false, screenshotsEnabled: false, guestRequestsEnabled: guestForm })));
  await page.route("**/api/v1/feedback/mine*", (route) => route.fulfill(json(requests.map((r) => ({ ...r, hasNewAnswer: waiting > 0 })))));
  await page.route("**/api/v1/feedback/*/messages", (route) => route.fulfill(json([ANSWER])));
  await page.route("**/api/v1/support/requests/new-answers", (route) => route.fulfill(json({ count: waiting })));
  await page.route("**/api/v1/support/requests/*/read", (route) => {
    server.read.push(new URL(route.request().url()).pathname.split("/").at(-2)!);
    waiting = 0;
    return route.fulfill({ status: 204 });
  });
  await page.route(/\/api\/v1\/support\/(guest\/)?requests$/, (route) => {
    server.sent.push(route.request().postDataJSON());
    return route.fulfill(json({ id: REQUEST.id, reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" }, 201));
  });
  return server;
}
const signIn = (page: Page): Promise<void> => loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
const personWindow = (page: Page): Locator => page.getByRole("dialog", { name: "Talk to a person" });
const scan = async (page: Page, what: string): Promise<void> => {
  const { violations } = await new AxeBuilder({ page }).include('section[role="dialog"]').withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
};
/** What runs past the window's right side, or past the screen's. */
const tooWide = (window: Locator): Promise<string[]> => window.evaluate((el) => {
  const right: number = Math.min(el.getBoundingClientRect().right, innerWidth) + 1;
  return Array.from(el.querySelectorAll("*")).filter((e) => e.getBoundingClientRect().right > right).map((e) => e.outerHTML.slice(0, 90));
});

/** The dot against the ring around it (the page's colour): axe doesn't measure a shape without text, and WCAG 1.4.11 asks for 3:1. */
const dotContrast = (dot: Locator): Promise<number> => dot.evaluate((el) => {
  const canvas = document.createElement("canvas").getContext("2d", { willReadFrequently: true })!;
  const luminance = (colour: string): number => {
    canvas.fillStyle = colour;
    canvas.fillRect(0, 0, 1, 1);
    const [r, g, b] = Array.from(canvas.getImageData(0, 0, 1, 1).data).map((v) => v / 255).map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const { backgroundColor, borderTopColor } = getComputedStyle(el);
  const [light, dark] = [luminance(backgroundColor), luminance(borderTopColor)].sort((a, b) => b - a);
  return (light + 0.05) / (dark + 0.05);
});

for (const size of [DESKTOP, PHONE]) {
  test(`${size.width}px: the dot on the help button leads to the answer, and is gone once it was read`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { requests: [REQUEST] });
    await signIn(page);
    await page.goto("/payments");
    const button = page.getByRole("button", { name: "Open help. You have an answer" });
    const dot = button.locator("[data-new-answer]");
    await expect(dot).toBeVisible();
    const [dotBox, buttonBox] = [(await dot.boundingBox())!, (await button.boundingBox())!];
    expect(dotBox.width).toBeGreaterThanOrEqual(12);
    expect(dotBox.x + dotBox.width, "on the button, not beside it").toBeLessThanOrEqual(buttonBox.x + buttonBox.width + 1);
    expect(await dotContrast(dot), "seen on the page behind it").toBeGreaterThanOrEqual(3);
    expect((await new AxeBuilder({ page }).include("[data-help-button]").withTags(WCAG_TAGS).analyze()).violations.map((v) => v.id)).toEqual([]);

    await button.click();
    await expect(personWindow(page).getByText(ANSWER.body)).toBeVisible();
    await expect.poll(() => server.read).toEqual([REQUEST.id]);
    await scan(page, "a request with an answer");
    expect(await tooWide(personWindow(page))).toEqual([]);

    await page.keyboard.press("Escape");
    await expect(page.getByRole("button", { name: "Open help", exact: true })).toBeVisible();
    await expect(page.locator("[data-new-answer]")).toHaveCount(0);
  });
}

for (const { size, text200 } of [{ size: DESKTOP, text200: false }, { size: PHONE, text200: false }, { size: { width: 320, height: 640 }, text200: true }]) {
  test(`${size.width}px${text200 ? " and 200% text" : ""}: a new request, its mistakes, and who got it`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { text200 });
    await signIn(page);
    await page.goto("/?chat=request");
    const window = personWindow(page);
    await expect(window.getByLabel("What's it about?")).toBeVisible();
    await scan(page, "the form");
    await window.getByRole("button", { name: "Send message" }).click();
    await expect(window.getByText("Pick what it's about.")).toBeVisible();
    await scan(page, "the form with mistakes");
    expect(await tooWide(window)).toEqual([]);

    await window.getByLabel("What's it about?").selectOption({ label: "How the app works" });
    await window.getByLabel("Message").fill("Where do I change my opening hours?");
    await window.getByRole("button", { name: "Send message" }).click();
    await expect(window.getByText(/^Sent\. The TattooOS team reads it/)).toBeVisible();
    await expect(window.getByText("SR-1A2B3C4D")).toBeVisible();
    expect(server.sent).toEqual([{
      text: "Where do I change my opening hours?", category: "Platform", reader: "PlatformAdmin", aboutStudioOwner: false, studioId: null, conversationId: null,
    }]);
  });
}

for (const [path, size] of [["/discover", DESKTOP], ["/pricing", PHONE]] as const) {
  test(`a visitor on ${path} at ${size.width}px writes to a person without leaving the page`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { guestForm: true });
    await page.goto(path);
    await page.getByRole("button", { name: "Open help" }).click();
    await page.getByRole("button", { name: "Talk to a person" }).click();
    const window = personWindow(page);
    await window.getByLabel("Message").fill("How do I sign up my studio?");
    await window.getByLabel("Your email").fill("visitor@example.test");
    await window.getByRole("button", { name: "Send message" }).click();
    await expect(window.getByText("Tick the box, so we may use your email to answer.")).toBeVisible();
    await scan(page, "the visitor's form with a mistake");
    expect(server.sent).toEqual([]);

    await window.getByRole("checkbox", { name: "We'll use this email only to answer this request" }).check();
    await window.getByRole("button", { name: "Send message" }).click();
    await expect(window.getByText(/^Sent\. The TattooOS team reads it and answers by email/)).toBeVisible();
    expect(server.sent).toEqual([{ text: "How do I sign up my studio?", email: "visitor@example.test", consent: true, conversationId: null }]);
    await expect(page).toHaveURL(new RegExp(`${path}$`));
  });
}
