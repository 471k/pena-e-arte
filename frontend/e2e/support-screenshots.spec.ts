import { test, expect, type Locator, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, answerOutsideRequests, loginAs, mockApiFallback, mockPublicStudio } from "./helpers";
import { drawPicture, readPicture, withPhoneDetails } from "./pictures";

// SUPPORT-ASSISTANT 17.3 (24 Dec 2026): a picture for the assistant or for a person. What only a real browser decides: that
// the file which leaves it is black where it was covered and has nothing hidden left in it, that covers land where the
// mouse, the finger or the keys put them, and that the editor fits a small phone with large text. The rest is the unit
// tests' part (PictureEditor.test.tsx, AssistantPictures.test.tsx).

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
/** Put behind the end of the picture, where a cropped screenshot can still have what was cut off. */
const CUT_OFF = "Ana Example, +355 69 000 0000";
const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};
const ANSWER = {
  id: "m1", outcome: "answered", reply: null, blocks: [{ kind: "paragraph", items: [[{ text: "That's your calendar.", bold: false, link: null }]] }], sources: [],
  suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false, offersStudio: false, createdAt: "2026-12-24T12:00:00Z",
};

interface Server { uploads: { bytes: Buffer; type: string }[]; sent: unknown[] }
async function prepare(page: Page, { guest = false, assistant = true, text200 = false } = {}): Promise<Server> {
  const server: Server = { uploads: [], sent: [] };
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
  const base = guest ? "support/guest" : "support";
  await page.route(`**/api/v1/${base}/config`, (route) =>
    route.fulfill(json({ assistantEnabled: assistant, screenshotsEnabled: true, guestRequestsEnabled: true })));
  await page.route("**/api/v1/support/requests/new-answers", (route) => route.fulfill(json({ count: 0 })));
  await page.route("**/api/v1/feedback/mine*", (route) => route.fulfill(json([])));
  await page.route(`**/api/v1/${base}/conversations`, (route) =>
    route.fulfill(json({ id: "chat-1", sessionToken: guest ? "token-of-this-test" : null, greeting: "" }, 201)));
  await page.route(`**/api/v1/${base}/conversations/*/messages`, (route) => {
    server.sent.push(route.request().postDataJSON());
    return route.fulfill(json(ANSWER));
  });
  await page.route(`**/api/v1/${base}/requests`, (route) => {
    server.sent.push(route.request().postDataJSON());
    return route.fulfill(json({ id: "r1", reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" }, 201));
  });
  await page.route(`**/api/v1/${base}/screenshots/presign`, (route) => route.fulfill(json({
    id: `picture-${server.uploads.length + 1}`, uploadUrl: "https://storage.test/upload", sessionToken: guest ? "token-of-this-test" : null,
  })));
  await page.route("https://storage.test/**", (route) => {
    if (route.request().method() === "PUT") server.uploads.push({ bytes: route.request().postDataBuffer()!, type: route.request().headers()["content-type"] });
    return route.fulfill({ status: 200, headers: { "access-control-allow-origin": "*", "access-control-allow-headers": "*", "access-control-allow-methods": "PUT" } });
  });
  return server;
}
const signIn = (page: Page): Promise<void> => loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
const editor = (page: Page): Locator => page.getByRole("dialog", { name: "Cover what's private" });
const stage = (page: Page): Locator => page.getByRole("application", { name: "Your picture" });
const confirm = (page: Page): Locator => editor(page).getByRole("checkbox", { name: "I've covered names, contact details and anything private" });
const scan = async (page: Page, part: string, what: string): Promise<void> => {
  const { violations } = await new AxeBuilder({ page }).include(part).withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
};
const tooWide = (part: Locator): Promise<string[]> => part.evaluate((el) => {
  const right: number = Math.min(el.getBoundingClientRect().right, innerWidth) + 1;
  return Array.from(el.querySelectorAll("*")).filter((e) => e.getBoundingClientRect().right > right).map((e) => e.outerHTML.slice(0, 120));
});

/** What a person sees at its middle is really it, and not something that lies over it. axe doesn't look for that. An open
 *  dialog takes the clicks from the page behind it, and elementFromPoint skips what can't be clicked: hence the body. */
const isOnTop = (part: Locator): Promise<boolean> => part.evaluate((el) => {
  const { x, y, width, height } = el.getBoundingClientRect();
  const before: string = document.body.style.pointerEvents;
  document.body.style.pointerEvents = "auto";
  const seen: Element | null = document.elementFromPoint(x + width / 2, y + height / 2);
  document.body.style.pointerEvents = before;
  return el.contains(seen);
});

/** As a phone took it: on its side with a note to turn it, with a place in it, and with something behind its end. Shown upright it is 400 by 600, red above blue. */
async function phonePicture(page: Page): Promise<Buffer> {
  const picture: Buffer = Buffer.concat([withPhoneDetails(await drawPicture(page, "image/jpeg", 600, 400)), Buffer.from(CUT_OFF)]);
  expect(picture.includes("Exif") && picture.includes(CUT_OFF), "the picture has nothing to lose").toBe(true);
  return picture;
}
async function pick(page: Page, buffer: Buffer): Promise<void> {
  await page.getByLabel("Add a screenshot").and(page.locator("input")).setInputFiles({ name: "IMG_0001.jpg", mimeType: "image/jpeg", buffer });
  await expect(editor(page)).toBeVisible();
  await expect.poll(async () => (await stage(page).boundingBox())!.height, "the picture is there").toBeGreaterThan(100);
}

test("what leaves the browser is black where it was covered, and has nothing hidden in it", async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 800 });
  const server = await prepare(page);
  await signIn(page);
  await page.goto("/clients");
  await page.getByRole("button", { name: "Open help" }).click();
  await pick(page, await phonePicture(page));

  // Drawn with the mouse over the upper left corner, from inside to beyond the edge.
  const { x, y, width, height } = (await stage(page).boundingBox())!;
  await page.mouse.move(x + width / 2, y + height / 4);
  await page.mouse.down();
  await page.mouse.move(x + 10, y + 10, { steps: 4 });
  await page.mouse.move(x - 20, y - 20, { steps: 4 });
  await page.mouse.up();
  await expect(stage(page).getByRole("button", { name: "Cover 1 of 1" })).toBeFocused();
  await expect(editor(page).getByRole("button", { name: "Add picture" })).toBeDisabled();
  await confirm(page).check();
  await editor(page).getByRole("button", { name: "Add picture" }).click();
  await expect(editor(page)).toBeHidden();
  expect(server.uploads, "nothing is uploaded before the question is sent").toEqual([]);

  await page.getByRole("textbox", { name: "Ask me anything about the app" }).fill("What is this?");
  await page.getByRole("textbox", { name: "Ask me anything about the app" }).press("Enter");
  await expect(page.getByText("That's your calendar.")).toBeVisible();
  expect(server.sent).toEqual([{ text: "What is this?", route: "/clients", screenshotId: "picture-1" }]);
  expect(server.uploads).toHaveLength(1);
  const { bytes, type } = server.uploads[0];
  expect(type).toBe("image/jpeg");
  for (const hidden of ["Exif", CUT_OFF, "IMG_0001"]) expect(bytes.includes(hidden), hidden).toBe(false);
  const seen = await readPicture(page, bytes, type);
  expect([seen.width, seen.height], "turned upright").toEqual([400, 600]);
  for (const colour of seen.topLeft.slice(0, 3)) expect(colour, "covered").toBeLessThan(6);
  expect(seen.bottomLeft[2], "not covered: still blue").toBeGreaterThan(200);

  await expect(page.getByRole("img", { name: "The picture you sent" })).toBeVisible();
  await scan(page, 'section[role="dialog"]', "the chat with a picture");
});

for (const { name, size, text200 } of [
  { name: "on a computer", size: { width: 1280, height: 800 }, text200: false },
  { name: "on a phone", size: { width: 390, height: 844 }, text200: false },
  { name: "on a small phone with text at 200%", size: { width: 320, height: 640 }, text200: true },
]) {
  test(`a visitor covers a picture with the keyboard and sends it to a person ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { guest: true, assistant: false, text200 });
    await page.goto("/pricing");
    await page.getByRole("button", { name: "Open help" }).click();
    await page.getByRole("button", { name: "Talk to a person" }).click();
    const window = page.getByRole("dialog", { name: "Talk to a person" });
    await window.getByLabel("Message").fill("What does this message mean?");
    await window.getByLabel("Your email").fill("visitor@example.test");
    await pick(page, await phonePicture(page));

    await expect(stage(page)).toBeFocused();
    // The public pages' header lies above ordinary dialogs, and this one is as tall as the window.
    const title = editor(page).getByRole("heading", { name: "Cover what's private" });
    await title.scrollIntoViewIfNeeded();
    await expect.poll(() => isOnTop(title), "the editor's title is not under the page's header").toBe(true);
    await page.keyboard.press("n");
    const cover = stage(page).getByRole("button", { name: "Cover 1 of 1" });
    await expect(cover).toBeFocused();
    const before = (await cover.boundingBox())!;
    await page.keyboard.press("ArrowRight");
    await page.keyboard.press("Shift+ArrowDown");
    const after = (await cover.boundingBox())!;
    expect(after.x).toBeGreaterThan(before.x);
    expect(after.height).toBeGreaterThan(before.height);
    await scan(page, '[role="dialog"][data-state="open"]', "the editor with a cover");
    expect(await tooWide(editor(page))).toEqual([]);

    await editor(page).getByRole("button", { name: "Cover everything" }).click();
    await confirm(page).check();
    await editor(page).getByRole("button", { name: "Add picture" }).scrollIntoViewIfNeeded();
    await expect(editor(page).getByRole("button", { name: "Add picture" })).toBeInViewport({ ratio: 1 });
    await editor(page).getByRole("button", { name: "Add picture" }).click();
    await expect(editor(page)).toBeHidden();
    await expect(window.getByRole("checkbox", { name: /^Send this picture with my request/ })).toBeChecked();
    await scan(page, 'section[role="dialog"]', "the form with a picture");
    expect(await tooWide(window)).toEqual([]);

    await window.getByRole("checkbox", { name: "We'll use this email only to answer this request" }).check();
    await window.getByRole("button", { name: "Send message" }).click();
    await expect(window.getByText(/^Sent\./)).toBeVisible();
    expect(server.sent).toEqual([{
      text: "What does this message mean?", email: "visitor@example.test", consent: true, conversationId: null, screenshotIds: ["picture-1"],
    }]);
    const seen = await readPicture(page, server.uploads[0].bytes, server.uploads[0].type);
    for (const colour of [...seen.topLeft.slice(0, 3), ...seen.bottomLeft.slice(0, 3)]) expect(colour, "covered").toBeLessThan(6);
  });
}

test("a finger puts a cover where it taps, and the page behind it doesn't move", async ({ browser, baseURL, colorScheme }) => {
  const context = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true, baseURL, colorScheme });
  const page = await context.newPage();
  await prepare(page, { guest: true });
  await page.goto("/pricing");
  await page.getByRole("button", { name: "Open help" }).tap();
  await pick(page, await phonePicture(page));
  const { x, y, width, height } = (await stage(page).boundingBox())!;
  await page.touchscreen.tap(x + width / 2, y + height * 0.75);
  const cover = (await stage(page).getByRole("button", { name: "Cover 1 of 1" }).boundingBox())!;
  expect(Math.abs(cover.x + cover.width / 2 - (x + width / 2))).toBeLessThan(3);
  expect(Math.abs(cover.y + cover.height / 2 - (y + height * 0.75))).toBeLessThan(3);
  expect(await stage(page).evaluate((el) => getComputedStyle(el).touchAction)).toBe("none");
  await context.close();
});
