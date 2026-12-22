import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, mockApiFallback, loginAs, answerOutsideRequests } from "./helpers";

// MESSAGES-REST steps 3 and 4 (22 Dec 2026): the client beside the conversation, saved replies and team notes. The rules
// are in src/features/messaging's and clients' tests; here it is layout, focus and the cursor in a real text box.

const json = (b: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(b) });
const NAME = "Ana Hoxha-Përmeti";
const CLIENT = {
  clientId: "client-1", firstName: "Ana", lastName: "Hoxha-Përmeti",
  nextAppointment: {
    id: "appt-1", startsAt: "2026-12-24T13:00:00Z", durationMinutes: 240, serviceName: "Full-day session", artistName: "Bora Demo",
    status: "Pending", depositAmount: 5000, currency: "ALL", depositState: "Not paid yet", consentState: "Signed", consentFormId: "form-1",
  },
  latestDesign: { id: "design-1", title: "Peony half sleeve with lettering", status: "InReview", waitingOn: "Client" },
};

async function openConversation(page: Page, width: number, height: number) {
  await page.setViewportSize({ width, height });
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  let replies = [
    { id: "r1", title: "Aftercare, first week", body: "Keep it clean and dry, and don't scratch it.", canEdit: false },
    { id: "r2", title: "Price list", body: "A small piece starts at 5,000 lek.", canEdit: true },
  ];
  await page.route("**/api/v1/studios/me", (r) => r.fulfill(json({ id: STUDIO_ID, name: "Tinta & Alma", timezone: "Europe/Tirane", currency: "ALL", trialExpiresAt: null })));
  await page.route("**/api/v1/conversations", (r) => r.fulfill(json([{
    id: "conv-0", otherUserId: "u-0", otherRole: "client", otherDisplayName: NAME, otherAvatarUrl: null,
    lastMessageAt: "2026-12-22T08:00:00Z", lastMessagePreview: "Can we move the session?", lastMessageFromMe: false,
    unreadCount: 0, createdAt: "2026-11-01T00:00:00Z",
  }])));
  await page.route("**/api/v1/conversations/conv-0/messages**", (r) => r.fulfill(json(Array.from({ length: 12 }, (_, i) => ({
    id: `m${i}`, conversationId: "conv-0", senderUserId: i % 2 ? "user-id-owner" : "u-0", senderRole: i % 2 ? "owner" : "client",
    body: `Message ${i + 1} about the session on Thursday`, createdAt: `2026-12-22T07:${10 + i}:00Z`, readAt: "2026-12-22T08:00:00Z",
  })))));
  await page.route("**/api/v1/conversations/conv-0/client", (r) => r.fulfill(json(CLIENT)));
  let notes = [
    { id: "n1", authorName: "Bora Demo", body: "Prefers mornings.\nComes with her sister.", createdAt: "2026-12-10T09:30:00Z", editedAt: "2026-12-11T09:30:00Z", canEdit: false, canDelete: true },
  ];
  await page.route("**/api/v1/clients/client-1", (r) => r.fulfill(json({
    id: "client-1", studioId: STUDIO_ID, firstName: "Ana", lastName: "Hoxha-Përmeti", email: "ana@example.com", phone: null, createdAt: "2026-01-10T09:00:00Z",
    userId: "u-0", artistId: null, artistName: null, erasureRequestedAt: null, archivedAt: null,
  })));
  await page.route("**/api/v1/clients/client-1/profile", (r) => r.fulfill(json(null)));
  await page.route("**/api/v1/clients/*/portable-profile", (r) => r.fulfill(json(null)));
  await page.route("**/api/v1/clients/client-1/notes**", (r) => {
    if (r.request().method() !== "POST") return r.fulfill(json(notes));
    const note = {
      id: "n2", authorName: "Olta Demo", body: (r.request().postDataJSON() as { body: string }).body, createdAt: "2026-12-22T09:00:00Z",
      editedAt: null as unknown as string, canEdit: true, canDelete: true,
    };
    notes = [note, ...notes];
    return r.fulfill(json(note, 201));
  });
  await page.route("**/api/v1/saved-replies**", (r) => {
    const method = r.request().method();
    if (method === "POST") {
      const reply = { id: "r3", canEdit: true, ...(r.request().postDataJSON() as { title: string; body: string }) };
      replies = [...replies, reply];
      return r.fulfill(json(reply, 201));
    }
    return r.fulfill(json(replies));
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.evaluate(() => {
    history.pushState({}, "", "/messages?conversation=conv-0");
    dispatchEvent(new PopStateEvent("popstate", { state: {} }));
  });
  await expect(box(page)).toBeVisible();
}

const box = (page: Page) => page.getByRole("textbox", { name: `Message to ${NAME}` });
const aside = (page: Page) => page.getByRole("complementary", { name: `About ${NAME}` });
const overflow = (page: Page) => page.evaluate(() => {
  const root = document.documentElement;
  return { down: root.scrollHeight - root.clientHeight, sideways: root.scrollWidth - root.clientWidth };
});
const violations = async (page: Page) => {
  await page.evaluate(() => Promise.all(document.getAnimations().map((a) => a.finished.catch(() => {}))));
  const { violations: found } = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"]).analyze();
  return found.map((v) => `${v.id}: ${v.nodes[0]?.html}`);
};
const shot = async (page: Page, name: string) => {
  if (process.env.SHOTS) await page.screenshot({ path: `${process.env.SHOTS}/${name}-${page.viewportSize()!.width}-${test.info().project.name}.png` });
};

for (const [width, height] of [[1440, 900], [1280, 800]] as const) {
  test(`${width}px: the client is beside the conversation`, async ({ page }) => {
    await openConversation(page, width, height);
    await expect(aside(page).getByRole("link", { name: "Peony half sleeve with lettering" })).toBeInViewport({ ratio: 1 });
    expect((await aside(page).boundingBox())!.width).toBe(264);
    await expect(page.getByRole("button", { name: /^About/ })).toHaveCount(0);
    await expect(box(page)).toBeInViewport({ ratio: 1 });
    expect(await overflow(page)).toEqual({ down: 0, sideways: 0 });
    expect(await violations(page)).toEqual([]);
    await shot(page, "panel");
  });
}

for (const [width, height] of [[1279, 800], [390, 844], [320, 640]] as const) {
  test(`${width}px: the client opens from the conversation's header, and the button gets the focus back`, async ({ page }) => {
    await openConversation(page, width, height);
    await expect(aside(page)).toHaveCount(0);
    const button = page.getByRole("button", { name: "About Ana" });
    const size = (await button.boundingBox())!;
    expect(Math.min(size.width, size.height)).toBeGreaterThanOrEqual(44);
    // The name keeps room beside the buttons.
    expect((await page.getByRole("heading", { name: NAME }).boundingBox())!.width).toBeGreaterThan(60);
    expect(await overflow(page)).toEqual({ down: 0, sideways: 0 });
    await shot(page, "header");

    await button.click();
    const sheet = page.getByRole("dialog", { name: `About ${NAME}` });
    await expect(sheet.getByRole("link", { name: "Open form" })).toBeVisible();
    expect(await violations(page)).toEqual([]);
    expect((await sheet.boundingBox())!.width).toBeLessThanOrEqual(width - 48);
    await shot(page, "sheet");
    await page.keyboard.press("Escape");
    await expect(sheet).toHaveCount(0);
    await expect(button).toBeFocused();
    // The page isn't left locked behind it.
    await box(page).click();
    await expect(box(page)).toBeFocused();
  });
}

for (const [width, height] of [[1440, 900], [390, 844], [320, 640]] as const) {
  test(`${width}px: a saved reply goes in at the cursor, and a new one is kept`, async ({ page }) => {
    await openConversation(page, width, height);
    await box(page).fill("Hi Ana!  See you on Thursday.");
    await box(page).evaluate((el: HTMLTextAreaElement) => { el.focus(); el.setSelectionRange(8, 8); });

    await page.getByRole("button", { name: "Saved replies" }).click();
    const dialog = page.getByRole("dialog");
    await expect(dialog.getByRole("button", { name: /^Price list/ })).toBeInViewport({ ratio: 1 });
    expect(await violations(page)).toEqual([]);
    await shot(page, "replies");
    await dialog.getByRole("button", { name: /^Price list/ }).click();
    await expect(dialog).toHaveCount(0);
    await expect(box(page)).toBeFocused();
    await page.keyboard.type(" Is that fine?");
    await expect(box(page)).toHaveValue("Hi Ana! A small piece starts at 5,000 lek. Is that fine? See you on Thursday.");

    await page.getByRole("button", { name: "Saved replies" }).click();
    await dialog.getByRole("button", { name: "Save as reply" }).click();
    await expect(dialog.getByRole("textbox", { name: "Title" })).toBeFocused();
    await expect(dialog.getByRole("button", { name: "Save", exact: true })).toBeInViewport({ ratio: 1 });
    expect(await violations(page)).toEqual([]);
    await shot(page, "new-reply");
    await page.keyboard.type("Price, with a question");
    await page.keyboard.press("Enter");
    await expect(dialog.getByRole("button", { name: /^Price, with a question/ })).toBeVisible();
    await expect(dialog.getByRole("heading", { name: "Saved replies" })).toBeFocused();
    expect((await overflow(page)).sideways).toBe(0);
    await page.keyboard.press("Escape");
    await expect(page.getByRole("button", { name: "Saved replies" })).toBeFocused();
  });
}

for (const [width, height] of [[1440, 900], [390, 844], [320, 640]] as const) {
  test(`${width}px: "Add a note" writes for the team, not to the client, and the note is on the client's page too`, async ({ page }) => {
    await openConversation(page, width, height);
    const sent: string[] = [];
    page.on("request", (r) => { if (r.method() === "POST" && r.url().includes("/messages")) sent.push(r.url()); });

    await page.getByRole("button", { name: "Add a note" }).click();
    const panel = width >= 1280 ? aside(page) : page.getByRole("dialog", { name: `About ${NAME}` });
    const field = panel.getByRole("textbox", { name: "New team note" });
    await expect(field).toBeFocused();
    await expect(field).toBeInViewport({ ratio: 1 });
    await expect(panel.getByRole("button", { name: "Save note" })).toBeInViewport({ ratio: 1 });
    await page.keyboard.type("Likes to hear the price first.");
    expect(await violations(page)).toEqual([]);
    await shot(page, "note");
    await panel.getByRole("button", { name: "Save note" }).click();
    await expect(panel.getByRole("article").first()).toContainText("Likes to hear the price first.");
    await expect(field).toHaveValue("");
    expect(sent).toEqual([]);
    expect((await overflow(page)).sideways).toBe(0);
    await panel.getByRole("article").first().getByRole("button", { name: "Delete" }).click();
    await expect(panel.getByRole("group", { name: "Delete this note?" }).getByRole("button", { name: "Cancel" })).toBeFocused();
    expect(await violations(page)).toEqual([]);
    await shot(page, "note-delete");
    await page.keyboard.press("Enter");

    await panel.getByRole("link", { name: "Open profile" }).click();
    await expect(page.getByRole("heading", { name: "Team notes" })).toBeVisible();
    await expect(page.getByText("Likes to hear the price first.")).toBeVisible();
    expect(await violations(page)).toEqual([]);
    // Of this page only the notes are looked at: its header and tabs are wider than a 320px window, notes or not.
    const onPage = (await page.getByRole("textbox", { name: "New team note" }).boundingBox())!;
    expect(onPage.x + onPage.width).toBeLessThanOrEqual(width);
    await page.getByRole("heading", { name: "Team notes" }).scrollIntoViewIfNeeded();
    await shot(page, "note-on-page");
  });
}
