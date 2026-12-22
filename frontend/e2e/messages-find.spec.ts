import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";

// MESSAGES-REST step 2 (22 Dec 2026): finding a conversation or a message, sorting conversations, and a message that
// wasn't sent. The rules are in src/features/messaging's tests; here it is layout, focus and a lost connection.

const ME = "user-id-owner";
const json = (b: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(b) });
interface Row { id: string; name: string; role: "client" | "artist"; unread: number; marked: boolean; closed: boolean }
const PEOPLE: [string, Row["role"], number, boolean][] = [
  ["Ana Hoxha", "client", 0, false], ["Besa Koçi", "client", 2, false], ["Marco Ink", "artist", 0, false],
  ["Dritan Leka", "client", 0, true], ["Era Gjoka", "client", 0, false], ["Ilir Shehu", "client", 0, false],
];
const MESSAGES = Array.from({ length: 100 }, (_, i) => ({
  id: `m${i + 1}`, conversationId: "conv-0", senderUserId: i % 3 === 0 ? ME : "u-0", senderRole: i % 3 === 0 ? "owner" : "client",
  body: i === 24 ? "The rose goes above the wrist" : `Message ${i + 1} about the session on Thursday`,
  createdAt: new Date(Date.now() - (100 - i) * 5_400_000).toISOString(), readAt: new Date().toISOString(), clientMessageId: null as string | null,
}));

async function signIn(page: Page, width: number, height: number) {
  await page.setViewportSize({ width, height });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  const rows: Row[] = PEOPLE.map(([name, role, unread, closed], i) => ({ id: `conv-${i}`, name, role, unread, closed, marked: false }));
  const messages = [...MESSAGES];
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "ALL", trialExpiresAt: null })));
  await page.route("**/api/v1/conversations", (r) => r.fulfill(json(rows.map((c, i) => ({
    id: c.id, otherUserId: `u-${i}`, otherRole: c.role, otherDisplayName: c.name, otherAvatarUrl: null,
    lastMessageAt: new Date(Date.now() - i * 86_400_000).toISOString(), lastMessagePreview: "Can we move the session?", lastMessageFromMe: false,
    unreadCount: c.unread, createdAt: "2026-11-01T00:00:00Z", isMarkedUnread: c.marked, isClosed: c.closed,
  })))));
  await page.route("**/api/v1/conversations/search", (r) => {
    const { q } = r.request().postDataJSON() as { q: string };
    return r.fulfill(json(messages.filter((m) => m.body.toLowerCase().includes(q.toLowerCase())).slice(-20).reverse()
      .map((m) => ({ conversationId: "conv-0", messageId: m.id, createdAt: m.createdAt, fromMe: m.senderUserId === ME, snippet: m.body }))));
  });
  for (const [path, change] of Object.entries({
    read: (c: Row) => { c.unread = 0; c.marked = false; },
    unread: (c: Row) => { c.marked = true; },
    close: (c: Row) => { c.closed = true; },
    reopen: (c: Row) => { c.closed = false; },
  })) {
    await page.route(`**/api/v1/conversations/*/${path}`, (r) => {
      change(rows.find((c) => r.request().url().includes(`/${c.id}/`))!);
      return r.fulfill({ status: 204 });
    });
  }
  await page.route("**/api/v1/conversations/*/messages**", async (r) => {
    if (r.request().method() === "POST") {
      const { body, clientMessageId } = r.request().postDataJSON() as { body: string; clientMessageId: string };
      const sent = messages.find((m) => m.clientMessageId === clientMessageId)
        ?? { ...MESSAGES[0], id: `s${messages.length}`, body, clientMessageId, createdAt: new Date().toISOString() };
      if (!messages.includes(sent)) messages.push(sent);
      await r.fulfill(json(sent, 201));
      return;
    }
    const params = new URL(r.request().url()).searchParams;
    const before = params.get("before");
    const until = before ? messages.findIndex((m) => m.id === before) : messages.length;
    await r.fulfill(json(messages.slice(Math.max(0, until - Number(params.get("take"))), until)));
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await go(page, "/messages");
  await expect(row(page, "Ana Hoxha")).toBeVisible();
  return { messages };
}

/** Opens a page of the app without loading the document again. */
const go = (page: Page, path: string) => page.evaluate((to) => {
  history.pushState({}, "", to);
  dispatchEvent(new PopStateEvent("popstate", { state: {} }));
}, path);
const list = (page: Page) => page.getByRole("complementary", { name: "Conversations" });
const row = (page: Page, name: string) => list(page).getByRole("button", { name: new RegExp(`^${name}`) });
const field = (page: Page) => page.getByRole("searchbox", { name: "Search names and messages" });
const box = (page: Page) => page.getByRole("textbox", { name: "Message to Ana Hoxha" });
const pageScroll = (page: Page) => page.evaluate(() => {
  const root = document.documentElement;
  return { down: root.scrollHeight - root.clientHeight, sideways: root.scrollWidth - root.clientWidth };
});
const act = async (page: Page, item: string) => {
  await page.getByRole("button", { name: "More actions" }).click();
  await page.getByRole("menuitem", { name: item }).click();
};
const violations = async (page: Page) => {
  // Text that is still fading in reads as low contrast.
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))));
  const { violations: found } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze();
  return found.map((v) => `${v.id}: ${v.nodes[0]?.html}`);
};

for (const [width, height] of [[1278, 900], [390, 844], [320, 700]] as const) {
  test(`${width}px: search, open the message, filter, mark as unread, close and undo`, async ({ page }) => {
    await signIn(page, width, height);
    const wide = width > 1000;

    // A message three pages back is found, shown in the middle and outlined, and takes the keyboard's place.
    await field(page).fill("rose");
    const result = list(page).getByRole("button", { name: /The rose goes above the wrist/ });
    await expect(result.locator("strong")).toHaveText("rose");
    expect(await violations(page)).toEqual([]);
    await result.click();
    const found = page.locator('[data-message-id="m25"]');
    await expect(found).toBeInViewport({ ratio: 1 });
    await expect(found).toBeFocused();
    await expect(found.locator(".outline-2")).toBeVisible();
    if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/found-${width}-${test.info().project.name}.png` });
    await expect(box(page)).toBeInViewport({ ratio: 1 });
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
    const area = (await page.getByRole("region", { name: "Messages with Ana Hoxha" }).boundingBox())!;
    const at = (await found.boundingBox())!;
    expect(Math.abs(at.y + at.height / 2 - (area.y + area.height / 2))).toBeLessThan(60);
    await expect(found.locator(".outline-2")).toHaveCount(0);
    expect(await violations(page)).toEqual([]);

    if (!wide) {
      await page.getByRole("button", { name: "Back to all messages" }).click();
      await expect(result).toBeFocused();
    }
    await field(page).fill("");

    // Filters: every one can be reached and is tall enough.
    const filters = page.getByRole("group", { name: "Show" }).getByRole("button");
    await expect(filters).toHaveText(["All", "Unread 1", "Clients", "Artists", "Closed"]);
    for (const button of await filters.all()) {
      await button.focus();
      await expect(button).toBeInViewport({ ratio: 1 });
      expect((await button.boundingBox())!.height).toBeGreaterThanOrEqual(36);
    }
    await filters.filter({ hasText: "Closed" }).click();
    await expect(row(page, "Dritan Leka")).toBeVisible();
    await expect(row(page, "Era Gjoka")).toHaveCount(0);
    expect(page.url()).toContain("filter=closed");
    await filters.filter({ hasText: "All" }).click();

    // The keyboard goes back to the row; the menu doesn't leave the page locked behind it.
    await row(page, "Era Gjoka").click();
    await act(page, "Mark as unread");
    await expect(row(page, "Era Gjoka")).toHaveAccessibleName(/Marked as unread$/);
    await expect(row(page, "Era Gjoka")).toBeFocused();
    await expect(filters.nth(1)).toHaveText("Unread 2");
    if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/list-${width}-${test.info().project.name}.png` });

    await row(page, "Ilir Shehu").click();
    await act(page, "Close conversation");
    await expect(row(page, "Ilir Shehu")).toHaveCount(0);
    await expect(list(page)).toBeFocused();
    await page.getByRole("button", { name: "Undo" }).click();
    await expect(row(page, "Ilir Shehu")).toBeVisible();
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
    expect(await violations(page)).toEqual([]);
  });
}

for (const [width, height] of [[1278, 900], [390, 844], [320, 700]] as const) {
  test(`${width}px: without a connection a message waits as "Not sent", and Try again sends it once`, async ({ page, context }) => {
    const { messages } = await signIn(page, width, height);
    await row(page, "Ana Hoxha").click();
    await expect(page.getByText("Message 100 about the session on Thursday")).toBeInViewport();

    await context.setOffline(true);
    await page.route("**/api/v1/conversations/*/messages", (r) => (r.request().method() === "POST" ? r.abort("internetdisconnected") : r.fallback()));
    await box(page).fill("Can you come at ten instead of nine?");
    await page.getByRole("button", { name: "Send message" }).click();
    await expect(page.getByText("Not sent", { exact: true })).toBeInViewport({ ratio: 1 });
    // The notice doesn't lie over the box.
    const notice = (await page.getByText("Message to Ana Hoxha not sent.").boundingBox())!;
    expect(notice.y + notice.height).toBeLessThan((await box(page).boundingBox())!.y);
    if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/unsent-${width}-${test.info().project.name}.png` });
    await expect(box(page)).toHaveValue("");
    expect(await pageScroll(page)).toEqual({ down: 0, sideways: 0 });
    expect(await violations(page)).toEqual([]);

    // It is still there after a look at another page, and the row says so.
    await go(page, "/clients");
    await expect(page.getByRole("heading", { level: 1, name: "Messages" })).toHaveCount(0);
    await go(page, "/messages");
    await expect(row(page, "Ana Hoxha")).toHaveAccessibleName(/Not sent: Can you come at ten instead of nine\?/);

    await context.setOffline(false);
    await page.unroute("**/api/v1/conversations/*/messages");
    await row(page, "Ana Hoxha").click();
    await page.getByRole("button", { name: "Try again" }).click();
    await expect(page.getByText("Not sent", { exact: true })).toHaveCount(0);
    await expect(page.getByText(/^Can you come at ten instead of nine\? \d\d:\d\d$/)).toHaveCount(1);
    expect(messages.filter((m) => m.body.startsWith("Can you come"))).toHaveLength(1);
  });
}
