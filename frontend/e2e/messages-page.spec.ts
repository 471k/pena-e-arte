import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";

// MESSAGES-PAGE step 2 (22 Dec 2026): Messages fills the window and only the list and the conversation scroll. Before,
// a conversation opened at its oldest loaded message, the page grew to 2,187px and the message box left the window, and
// nothing before the last 30 messages could be reached. jsdom has no layout, so the scrolling itself is measured here;
// the rules around it (read, sending, days) are in src/features/messaging's tests.

const ME = "user-id-owner";
const json = (b: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(b) });
const LONG_LINK = `https://example.com/${"tattoo-reference-".repeat(12)}`;
const PEOPLE = ["Ana Hoxha", "Besa Koçi", "Marco Ink", "Dritan Leka", "Era Gjoka", "Ilir Shehu", "Jona Prifti", "Klea Muça",
  "Luan Bardhi", "Mira Topalli", "Nora Dushku", "Olti Kola", "Petrit Hysa", "Rina Zeqiri", "Sokol Marku", "Teuta Gashi"];
const CONVERSATIONS = PEOPLE.map((name, i) => ({
  id: `conv-${i}`, otherUserId: `u-${i}`, otherRole: name === "Marco Ink" ? "artist" : "client", otherDisplayName: name,
  otherAvatarUrl: null, lastMessageAt: new Date(Date.now() - i * 86_400_000).toISOString(),
  lastMessagePreview: "Can we move the session to Thursday afternoon?", lastMessageFromMe: i % 3 === 2, unreadCount: i % 4 === 1 ? 2 : 0,
  createdAt: "2026-11-01T00:00:00Z",
}));
const MESSAGES = Array.from({ length: 45 }, (_, i) => ({
  id: `m${i + 1}`, conversationId: "conv-0", senderUserId: i % 3 === 0 ? ME : "u-0", senderRole: i % 3 === 0 ? "owner" : "client",
  body: i === 40 ? `Something like this? ${LONG_LINK}` : `Message ${i + 1} about the session on Thursday`,
  createdAt: new Date(Date.now() - (45 - i) * 5_400_000).toISOString(), readAt: new Date().toISOString(),
}));

interface Options { width: number; height: number; cookieBar?: boolean }
async function signIn(page: Page, { width, height, cookieBar = false }: Options) {
  await page.setViewportSize({ width, height });
  if (!cookieBar) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  const messages = [...MESSAGES];
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "ALL", trialExpiresAt: null })));
  await page.route("**/api/v1/conversations", (r) => r.fulfill(json(CONVERSATIONS)));
  await page.route("**/api/v1/conversations/contacts", (r) => r.fulfill(json(
    PEOPLE.map((displayName, i) => ({ userId: `u-${i}`, role: "client", displayName, avatarUrl: null, existingConversationId: `conv-${i}` })))));
  await page.route("**/api/v1/conversations/*/read", (r) => r.fulfill({ status: 204 }));
  await page.route("**/api/v1/conversations/conv-0/messages**", async (r) => {
    if (r.request().method() === "POST") {
      const { body } = r.request().postDataJSON() as { body: string };
      const sent = { ...MESSAGES[0], id: `s${messages.length}`, body, createdAt: new Date().toISOString(), readAt: null };
      messages.push(sent as (typeof messages)[number]);
      await r.fulfill(json(sent, 201));
      return;
    }
    const params = new URL(r.request().url()).searchParams;
    const before = params.get("before");
    const until = before ? messages.findIndex((m) => m.id === before) : messages.length;
    await r.fulfill(json(messages.slice(Math.max(0, until - Number(params.get("take"))), until)));
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
}

/** Opens a page of the app without loading the document again. */
const go = (page: Page, path: string) => page.evaluate((to) => {
  history.pushState({}, "", to);
  dispatchEvent(new PopStateEvent("popstate", { state: {} }));
}, path);

const thread = (page: Page) => page.getByRole("region", { name: "Messages with Ana Hoxha" });
const box = (page: Page) => page.getByRole("textbox", { name: "Message to Ana Hoxha" });
const send = (page: Page) => page.getByRole("button", { name: "Send message" });
/** A message by its words; its time is part of the same line. */
const saying = (page: Page, words: string) => thread(page).getByText(new RegExp(`^${words} (\\d\\d:\\d\\d|Sending…)$`));
const message = (page: Page, n: number) => saying(page, `Message ${n} about the session on Thursday`);
const pageScroll = (page: Page) => page.evaluate(() => {
  const root = document.documentElement;
  return { down: root.scrollHeight - root.clientHeight, sideways: root.scrollWidth - root.clientWidth };
});
const openAna = async (page: Page) => {
  await go(page, "/messages?conversation=conv-0");
  await expect(message(page, 45)).toBeInViewport({ ratio: 1 });
};
const inWindow = async (page: Page) => {
  await expect(box(page)).toBeInViewport({ ratio: 1 });
  await expect(send(page)).toBeInViewport({ ratio: 1 });
};

for (const { width, height, cookieBar } of [
  { width: 1278, height: 1113 }, { width: 1366, height: 640 }, { width: 390, height: 844 },
  { width: 1278, height: 900, cookieBar: true }, { width: 390, height: 844, cookieBar: true },
] as Options[]) {
  test(`${width} x ${height}${cookieBar ? " with the cookie bar" : ""}: the page stands still, the box stays in it, and every message can be reached`, async ({ page }) => {
    await signIn(page, { width, height, cookieBar });
    await openAna(page);
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
    await inWindow(page);
    if (cookieBar) {
      const bar = (await page.locator("[data-cookie-banner]").boundingBox())!;
      const sendBox = (await send(page).boundingBox())!;
      expect(sendBox.y + sendBox.height).toBeLessThanOrEqual(bar.y + 1);
    }

    // Up to the first message, a wheel turn at a time as a person would, while the older ones load.
    await thread(page).hover();
    await expect(async () => {
      await page.mouse.wheel(0, -1200);
      await expect(message(page, 1)).toBeInViewport({ timeout: 250 });
    }).toPass({ timeout: 15_000 });
    await expect(page.getByText("This is the start of your conversation.")).toBeVisible();
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
    await inWindow(page);
  });
}

test("older messages come in above without moving the line being read", async ({ page }) => {
  await signIn(page, { width: 1278, height: 800 });
  await openAna(page);
  let release: () => void = () => {};
  const held = new Promise<void>((r) => { release = r; });
  await page.route("**/messages?take=30&before=**", async (r) => { await held; await r.fallback(); });

  await thread(page).evaluate((el) => { el.scrollTop = 0; });
  await expect(page.getByText("Loading older messages…")).toBeVisible();
  const top = (n: number) => message(page, n).evaluate((el) => Math.round(el.getBoundingClientRect().top));
  const before = await top(18);
  release();
  await expect(page.getByText("This is the start of your conversation.")).toBeAttached();

  expect(Math.abs((await top(18)) - before)).toBeLessThanOrEqual(1);
});

test("two messages in a row without touching the mouse, and the page follows them", async ({ page }) => {
  await signIn(page, { width: 1278, height: 800 });
  await openAna(page);
  await box(page).click();
  await page.keyboard.type("Thursday at ten works");
  await page.keyboard.press("Enter");
  await page.keyboard.type("See you then");
  await page.keyboard.press("Enter");

  await expect(saying(page, "See you then")).toBeInViewport({ ratio: 1 });
  await expect(page.getByText("Sending…")).toHaveCount(0);
  await expect(saying(page, "Thursday at ten works")).toHaveCount(1);
  await expect(box(page)).toBeFocused();
  await expect(box(page)).toHaveValue("");
});

for (const [width, height] of [[844, 390], [320, 256]] as const) {
  test(`${width} x ${height}: a window too short for both scrolls as a page, and every control can be reached`, async ({ page }) => {
    await signIn(page, { width, height });
    await go(page, "/messages?conversation=conv-0");
    await expect(message(page, 45)).toBeAttached();
    expect((await pageScroll(page)).down).toBeGreaterThan(0);
    expect((await pageScroll(page)).sideways).toBeLessThanOrEqual(0);
    for (const control of [box(page), send(page), message(page, 45)]) {
      await control.scrollIntoViewIfNeeded();
      await expect(control).toBeInViewport();
    }
    if (width < 800) {
      const back = page.getByRole("button", { name: "Back to all messages" });
      await back.scrollIntoViewIfNeeded();
      await back.click();
      await expect(page.getByRole("button", { name: /^Ana Hoxha/ })).toBeFocused();
    }
  });
}

test("a phone: one row above the conversation, the arrow takes the cursor, and Back returns to the row", async ({ page }) => {
  await signIn(page, { width: 390, height: 844 });
  await go(page, "/messages");
  await page.getByRole("button", { name: /^Ana Hoxha/ }).click();
  await expect(message(page, 45)).toBeInViewport();

  // 56px of top bar and 56px of the conversation's own row.
  expect(Math.round((await thread(page).boundingBox())!.y)).toBe(112);
  await expect(page.getByRole("button", { name: "New message" })).toBeHidden();
  await expect(page.getByRole("heading", { level: 1, name: "Messages" })).toBeAttached();
  const back = page.getByRole("button", { name: "Back to all messages" });
  await expect(back).toBeFocused();
  const size = (await back.boundingBox())!;
  expect([size.width, size.height]).toEqual([44, 44]);

  await page.goBack();
  await expect(page.getByRole("button", { name: /^Ana Hoxha/ })).toBeFocused();
  await expect(page.getByRole("button", { name: "New message" })).toBeVisible();
});

test("320px: a long link wraps inside its bubble", async ({ page }) => {
  await signIn(page, { width: 320, height: 800 });
  await openAna(page);
  const link = page.getByRole("link", { name: /^https:\/\/example\.com/ });
  await link.scrollIntoViewIfNeeded();
  const right = await link.evaluate((el) => Math.max(...Array.from(el.getClientRects(), (r) => r.right)));
  expect(right).toBeLessThanOrEqual(320);
  expect((await pageScroll(page)).sideways).toBeLessThanOrEqual(0);
});

test("the list scrolls by itself, and its last row can be reached", async ({ page }) => {
  await signIn(page, { width: 1278, height: 600 });
  await go(page, "/messages");
  await expect(page.getByText("Choose a conversation, or start a new one.")).toBeInViewport();
  const last = page.getByRole("button", { name: /^Teuta Gashi/ });
  await expect(last).not.toBeInViewport();
  await page.getByRole("button", { name: /^Ana Hoxha/ }).hover();
  await page.mouse.wheel(0, 2000);
  await expect(last).toBeInViewport({ ratio: 1 });
  expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
});

test.describe("on a touch screen", () => {
  test.use({ isMobile: true, hasTouch: true });

  test("the box is one 44px line that grows to five, and Return adds a line", async ({ page }) => {
    await signIn(page, { width: 390, height: 844 });
    await openAna(page);
    const height = async () => Math.round((await box(page).boundingBox())!.height);
    expect(await height()).toBe(44);
    await expect(page.getByText(/Enter sends/)).toHaveCount(0);

    await box(page).tap();
    await page.keyboard.type("One");
    await page.keyboard.press("Enter");
    await page.keyboard.type("Two");
    await expect(box(page)).toHaveValue("One\nTwo");
    const two = await height();
    expect(two).toBeGreaterThan(60);
    await box(page).fill(Array.from({ length: 12 }, (_, i) => `Line ${i}`).join("\n"));
    const most = await height();
    expect(most).toBeGreaterThan(two);
    expect(most).toBeLessThan(140);
    await inWindow(page);
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });

    // The keyboard stays away from the list of people until the person asks for it.
    await page.getByRole("button", { name: "Back to all messages" }).tap();
    await page.getByRole("button", { name: "New message" }).tap();
    await expect(page.getByRole("heading", { name: "New message" })).toBeFocused();
  });
});

test("New message: the cursor goes to the box after picking a name, and back to the button after Escape", async ({ page }) => {
  await signIn(page, { width: 1278, height: 800 });
  await go(page, "/messages");
  const open = page.locator("header").getByRole("button", { name: "New message" });
  await open.click();
  await page.keyboard.press("Escape");
  await expect(open).toBeFocused();

  await open.click();
  await page.keyboard.type("hoxha");
  await page.getByRole("dialog").getByRole("button", { name: /^Ana Hoxha/ }).click();
  await expect(box(page)).toBeFocused();
  await expect(page.getByRole("dialog")).toHaveCount(0);

  // A phone shows only the conversation, and starts on its arrow back.
  await page.setViewportSize({ width: 390, height: 844 });
  await go(page, "/messages");
  await open.click();
  await page.keyboard.type("hoxha");
  await page.getByRole("dialog").getByRole("button", { name: /^Ana Hoxha/ }).click();
  await expect(page.getByRole("button", { name: "Back to all messages" })).toBeFocused();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Back to all messages" })).toBeFocused();
});

test("axe finds nothing on the list, a conversation and New message", async ({ page }) => {
  await signIn(page, { width: 1278, height: 900 });
  const violations = async (selector?: string) => {
    const builder = new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]);
    const { violations: found } = await (selector ? builder.include(selector) : builder).analyze();
    return found.map((v) => `${v.id}: ${v.nodes[0]?.html}`);
  };
  await go(page, "/messages");
  await expect(page.getByText("Choose a conversation, or start a new one.")).toBeVisible();
  expect(await violations()).toEqual([]);
  await openAna(page);
  expect(await violations()).toEqual([]);
  await page.getByRole("button", { name: "New message" }).click();
  await expect(page.getByRole("searchbox", { name: "Search by name" })).toBeFocused();
  // The dialog fades in, and text that is still see-through reads as low contrast.
  await page.getByRole("dialog").evaluate((el) => Promise.all(el.getAnimations({ subtree: true }).map((a) => a.finished)));
  expect(await violations('[role="dialog"]')).toEqual([]);
});
