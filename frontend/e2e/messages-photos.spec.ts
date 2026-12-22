import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";
import { drawPicture, readPicture, withPhoneDetails } from "./pictures";

// MESSAGES-REST step 5 (22 Dec 2026): photos in messages. The rules are in ConversationThread.photos.test.tsx; this reads
// what really leaves the browser, and looks at the squares, the dialog and the keyboard. Storage is a stand-in.

const json = (b: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(b) });
const NAME = "Ana Demo";
const STORAGE = "https://storage.test";

interface Photo { id: string; url: string; width: number; height: number }

async function openConversation(page: Page, width: number, height: number) {
  const asked: { contentType: string; sizeBytes: number }[] = [];
  const uploaded: Buffer[] = [];
  const sent: { body: string; photos: { url: string; width: number; height: number }[] }[] = [];
  await page.setViewportSize({ width, height });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);

  const files = new Map<string, Buffer>([
    ["wide", await drawPicture(page, "image/jpeg", 1600, 900)],
    ["tall", await drawPicture(page, "image/jpeg", 900, 1600)],
    ["square", await drawPicture(page, "image/jpeg", 1000, 1000)],
  ]);
  const photo = (id: string, w: number, h: number): Photo => ({ id, url: `${STORAGE}/${id}`, width: w, height: h });
  const message = (id: string, minute: number, mine: boolean, body: string, photoCount = 0, photos: Photo[] | null = null) => ({
    id, conversationId: "conv-0", senderUserId: mine ? "user-id-owner" : "u-0", senderRole: mine ? "owner" : "client", body,
    createdAt: `2026-12-22T07:${10 + minute}:00Z`, readAt: "2026-12-22T08:00:00Z", photoCount, photos,
  });
  const messages = [
    message("m1", 1, false, "This one is from last year", 1, []),
    message("m2", 2, true, "Send me how it looks now, please."),
    message("m3", 3, false, "Healed well", 3, [photo("wide", 1600, 900), photo("tall", 900, 1600), photo("square", 1000, 1000)]),
  ];
  await page.route(`${STORAGE}/**`, (r) => {
    const name = r.request().url().split("/").pop()!;
    if (r.request().method() === "PUT") {
      const bytes = r.request().postDataBuffer()!;
      uploaded.push(bytes);
      files.set(name, bytes);
      return r.fulfill({ status: 200, headers: { "Access-Control-Allow-Origin": "*" } });
    }
    if (r.request().method() === "OPTIONS") {
      return r.fulfill({ status: 204, headers: { "Access-Control-Allow-Origin": "*", "Access-Control-Allow-Methods": "PUT", "Access-Control-Allow-Headers": "*" } });
    }
    const bytes = files.get(name);
    return bytes ? r.fulfill({ status: 200, contentType: "image/jpeg", body: bytes }) : r.fulfill({ status: 403 });
  });
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({ id: STUDIO_ID, name: "Demo", timezone: "Europe/Tirane", currency: "ALL", trialExpiresAt: null })));
  await page.route("**/api/v1/conversations", (r) => r.fulfill(json([{
    id: "conv-0", otherUserId: "u-0", otherRole: "artist", otherDisplayName: NAME, otherAvatarUrl: null,
    lastMessageAt: "2026-12-22T07:13:00Z", lastMessagePreview: "", lastMessagePhotoCount: 3, lastMessageFromMe: false,
    unreadCount: 0, createdAt: "2026-11-01T00:00:00Z",
  }])));
  await page.route("**/api/v1/conversations/settings", (r) => r.fulfill(json({ photosEnabled: true })));
  await page.route("**/api/v1/conversations/conv-0/photos/upload-url", (r) => {
    asked.push(r.request().postDataJSON() as (typeof asked)[number]);
    return r.fulfill(json({ uploadUrl: `${STORAGE}/new-${asked.length}`, publicUrl: `https://private.test/new-${asked.length}` }));
  });
  await page.route("**/api/v1/conversations/conv-0/messages**", (r) => {
    if (r.request().method() !== "POST") return r.fulfill(json(messages));
    const body = r.request().postDataJSON() as (typeof sent)[number];
    sent.push(body);
    const answer = message(`s${sent.length}`, 20 + sent.length, true, body.body, body.photos.length);
    messages.push({ ...answer, photos: body.photos.map((p) => photo(p.url.split("/").pop()!, p.width, p.height)) });
    return r.fulfill(json(answer, 201));
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.evaluate(() => {
    history.pushState({}, "", "/messages?conversation=conv-0");
    dispatchEvent(new PopStateEvent("popstate", { state: {} }));
  });
  await expect(page.getByRole("button", { name: "Add photos" })).toBeVisible();
  return { asked, uploaded, sent };
}

const box = (page: Page) => page.getByRole("textbox", { name: `Message to ${NAME}` });
const choose = (page: Page, ...picked: { name: string; mimeType: string; buffer: Buffer }[]) =>
  page.locator('input[type="file"]').setInputFiles(picked);
const loaded = (page: Page) => expect.poll(() => page.evaluate(() =>
  Array.from(document.images).every((i) => i.complete && i.naturalWidth > 0))).toBe(true);
const violations = async (page: Page) => {
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))));
  const { violations: found } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze();
  return found.map((v) => `${v.id}: ${v.nodes[0]?.html}`);
};
const sideways = (page: Page) => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
const shot = async (page: Page, name: string) => {
  if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/${name}-${page.viewportSize()!.width}-${test.info().project.name}.png` });
};

test("a phone photo leaves the browser smaller, the right way up, and without its place", async ({ page }) => {
  const { asked, uploaded, sent } = await openConversation(page, 1440, 900);
  const picture = withPhoneDetails(await drawPicture(page, "image/jpeg", 4000, 3000));
  expect(picture.includes("Exif"), "the test photo has nothing to lose").toBe(true);

  await choose(page, { name: "IMG_2041.jpg", mimeType: "image/jpeg", buffer: picture });
  await expect(page.getByRole("button", { name: "Remove photo 1" })).toBeVisible();
  expect(asked, "nothing is uploaded before it is sent").toEqual([]);
  await page.getByRole("button", { name: "Send message" }).click();
  await expect.poll(() => sent.length).toBe(1);

  expect(uploaded).toHaveLength(1);
  expect(uploaded[0].includes("Exif")).toBe(false);
  expect(asked).toEqual([{ contentType: "image/jpeg", sizeBytes: uploaded[0].length }]);
  const small = await readPicture(page, uploaded[0], "image/jpeg");
  expect(small).toMatchObject({ width: 1536, height: 2048 });
  expect(small.topLeft[0], "red on top").toBeGreaterThan(200);
  expect(sent[0]).toMatchObject({ body: "", photos: [{ url: "https://private.test/new-1", width: 1536, height: 2048 }] });
  await expect(page.getByRole("button", { name: "Open photo 1 of 1 from you" })).toBeVisible();
  await loaded(page);
  await expect(box(page)).toBeFocused();
});

for (const [width, height] of [[1440, 900], [390, 844], [320, 640]] as const) {
  test(`${width}px: choose, remove and send with the keyboard, and look at one`, async ({ page }) => {
    const { sent } = await openConversation(page, width, height);
    await loaded(page);
    const squares = page.getByRole("button", { name: /^Open photo \d of 3 from Ana Demo$/ });
    await expect(squares).toHaveCount(3);
    const [first, second, third] = await Promise.all([0, 1, 2].map(async (i) => (await squares.nth(i).boundingBox())!));
    expect([second.y, third.y], "three in a row").toEqual([first.y, first.y]);
    expect(Math.abs(first.width - first.height)).toBeLessThan(1);
    expect(first.width).toBeLessThanOrEqual(150);
    expect(first.width, "a finger finds it").toBeGreaterThanOrEqual(44);
    expect((await page.getByRole("button", { name: "Add photos" }).boundingBox())!).toMatchObject({ width: 44, height: 44 });

    const picture = await drawPicture(page, "image/jpeg", 800, 600);
    const pick = (n: number) => Array.from({ length: n }, (_, i) => ({ name: `${i}.jpg`, mimeType: "image/jpeg", buffer: picture }));
    await choose(page, ...pick(7));
    await expect(page.getByText("You can send up to 6 photos at a time.")).toBeVisible();
    await expect(page.getByRole("button", { name: /^Remove photo/ })).toHaveCount(6);
    expect(await sideways(page)).toBe(0);
    await expect(box(page)).toBeInViewport({ ratio: 1 });
    expect(await violations(page)).toEqual([]);
    await shot(page, "chosen");

    for (let left = 6; left > 1; left -= 1) {
      await page.getByRole("button", { name: "Remove photo 1" }).press("Enter");
      await expect(page.getByRole("button", { name: /^Remove photo/ })).toHaveCount(left - 1);
      await expect(page.getByRole("button", { name: "Add photos" })).toBeFocused();
    }
    await page.keyboard.press("Tab");
    await expect(box(page)).toBeFocused();
    await box(page).fill("And the other arm");
    await page.getByRole("button", { name: "Send message" }).press("Enter");
    await expect.poll(() => sent.length).toBe(1);
    expect(sent[0].photos).toHaveLength(1);
    await loaded(page);
    expect(await sideways(page)).toBe(0);
    expect(await violations(page)).toEqual([]);
    await shot(page, "conversation");

    await squares.nth(1).press("Enter");
    const dialog = page.getByRole("dialog", { name: "Photo 2 of 3 from Ana Demo" });
    await expect(dialog).toBeVisible();
    await loaded(page);
    const shown = (await dialog.getByRole("img").boundingBox())!;
    expect(shown.height / shown.width, "the whole of it").toBeCloseTo(1600 / 900, 1);
    expect(shown.x).toBeGreaterThanOrEqual(0);
    expect(shown.y + shown.height).toBeLessThanOrEqual(height);
    expect(await violations(page)).toEqual([]);
    await shot(page, "dialog");
    await page.keyboard.press("ArrowRight");
    await expect(page.getByRole("dialog", { name: "Photo 3 of 3 from Ana Demo" })).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(page.getByRole("dialog")).toHaveCount(0);
    await expect(squares.nth(2)).toBeFocused();
  });
}

test("a file that isn't a picture goes nowhere", async ({ page }) => {
  const { asked, sent } = await openConversation(page, 390, 844);
  await choose(page, { name: "broken.jpg", mimeType: "image/jpeg", buffer: Buffer.from("not a picture") });
  await expect(page.getByRole("alert").filter({ hasText: "We couldn’t read this picture. Try a JPEG, PNG or WebP." })).toBeVisible();
  await expect(page.getByRole("button", { name: "Send message" })).toBeDisabled();
  expect([asked, sent]).toEqual([[], []]);
});
