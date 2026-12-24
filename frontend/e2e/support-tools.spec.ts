import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { STUDIO_ID, OWNER_TOKEN, answerOutsideRequests, loginAs, makeJwt, mockApiFallback, mockPublicStudio } from "./helpers";

// SUPPORT-ASSISTANT 17.2 (24 Dec 2026): the owner's page for support requests, the inbox's new lists with the chat behind a
// request, and the figures. What a real layout decides: that all three fit a small phone with large text, and axe in both
// schemes. What each button sends, and who may see what, are the unit and integration tests' part.

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};
const BASE = {
  type: "SupportRequest", studioName: "Tinta & Alma", createdAt: "2026-12-20T10:00:00Z", resolvedAt: null, attachmentUrls: [],
  hasNewAnswer: false, chatReadAt: [],
};
const STUDIO_REQUESTS = [
  {
    ...BASE, id: "1a2b3c4d-0000-4000-8000-000000000000", title: "Can I bring my own drawing?", body: "Can I bring my own drawing?\nIt's a fern.",
    status: "Open", submitterRole: "client", routedTo: "StudioOwner", category: "Studio", submitterName: "Ana Example",
    clientId: "cccccccc-cccc-cccc-cccc-cccccccccccc", chatReadAt: ["2026-12-21T09:00:00Z"],
  },
  {
    ...BASE, id: "2a2b3c4d-0000-4000-8000-000000000000", title: "Averyveryverylongwordwithoutasinglespaceinitthatmustbreaksomewhere",
    body: "Averyveryverylongwordwithoutasinglespaceinitthatmustbreaksomewhere", status: "Reviewing", submitterRole: "artist",
    routedTo: "StudioOwner", category: "Platform", submitterName: null, clientId: null,
  },
];
const INBOX = [{
  ...BASE, id: "3a2b3c4d-0000-4000-8000-000000000000", title: "I can't find the price list", body: "I can't find the price list.", status: "Open",
  studioName: "TattooOS", submitterRole: "visitor", routedTo: "PlatformAdmin", category: "Other", source: "Guest", aboutStudioOwner: false,
  adminNote: null, guestEmail: "somebody.with.a.very.long.address.that.has.to.break@example.com", assignedToUserId: null, hasChat: true,
}];
const CHAT_FIGURES = {
  startedAt: "2026-12-20T09:50:00Z", deletedAt: "2026-12-27T09:50:00Z",
  answers: [
    { askedAt: "2026-12-20T09:51:00Z", outcome: "no-answer", articles: [], inputTokens: 0, outputTokens: 0, latencyMs: 12, helpful: null },
    { askedAt: "2026-12-20T09:52:00Z", outcome: "answered", articles: ["pricing-plans"], inputTokens: 4100, outputTokens: 190, latencyMs: 1840, helpful: false },
  ],
};
const CHAT_LINE = "where is the price list";
const FIGURES = {
  days: 7, chatsByDay: Array.from({ length: 7 }, (_, i) => ({ date: `2026-12-${18 + i}`, chats: [3, 0, 8, 5, 12, 7, 4][i] })),
  chats: 39, chatsWithRequest: 6, answered: 41, noAnswer: 9, helpful: 17, notHelpful: 4, requests: 8, modelCalls: 52, failedCalls: 1,
  costThisMonthUsd: 0.42, costAlertUsd: 15, costCeilingUsd: 30, state: "On",
  unanswered: [{ text: "can i pay with two cards at once", count: 4 }, { text: "averyveryverylongquestionwithoutasinglespacethatmustbreaksomewhereinthistable", count: 2 }],
};

async function prepare(page: Page, { text200 = false } = {}): Promise<{ reasons: unknown[] }> {
  const server: { reasons: unknown[] } = { reasons: [] };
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
  await page.route("**/api/v1/support/requests/new-answers", (route) => route.fulfill(json({ count: 0 })));
  await page.route("**/api/v1/support/studio-requests*", (route) =>
    route.fulfill(json({ items: STUDIO_REQUESTS, totalCount: 24, page: 1, pageSize: 20 })));
  await page.route("**/api/v1/feedback/*/messages", (route) => route.fulfill(json([])));
  await page.route(/\/api\/v1\/platform\/feedback(\?.*)?$/, (route) => route.fulfill(json(INBOX)));
  await page.route("**/api/v1/platform/feedback/assignees", (route) => route.fulfill(json([{ id: "user-id-admin", name: "Test Admin" }])));
  await page.route("**/api/v1/platform/feedback/*/chat", (route) => route.fulfill(json(CHAT_FIGURES)));
  await page.route("**/api/v1/platform/feedback/*/chat/read", (route) => {
    server.reasons.push(route.request().postDataJSON());
    return route.fulfill(json({ lines: [{ at: "2026-12-20T09:51:00Z", fromPerson: true, text: CHAT_LINE }] }));
  });
  await page.route("**/api/v1/platform/support-figures*", (route) => route.fulfill(json(FIGURES)));
  return server;
}

const signInAsOwner = (page: Page): Promise<void> => loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
const signInAsAdmin = (page: Page): Promise<void> => loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
const scan = async (page: Page, what: string, part = "main"): Promise<void> => {
  const { violations } = await new AxeBuilder({ page }).include(part).withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
};
/** What runs past the screen's right side. A wide table may scroll inside its own box (WCAG 1.4.10 leaves tables out). */
const tooWide = (page: Page): Promise<string[]> => page.locator("main").evaluate((main) =>
  Array.from(main.querySelectorAll("*"))
    .filter((e) => !e.closest(".overflow-x-auto") && e.getBoundingClientRect().right > innerWidth + 1)
    .map((e) => `${e.tagName} ${e.getAttribute("aria-label") ?? e.textContent?.slice(0, 40)}: ${e.className}`.slice(0, 160)));

const SCREENS = [
  { name: "on a computer", size: { width: 1280, height: 800 }, text200: false },
  { name: "on a phone", size: { width: 390, height: 844 }, text200: false },
  { name: "on a small phone with text at 200%", size: { width: 320, height: 720 }, text200: true },
] as const;

for (const { name, size, text200 } of SCREENS) {
  test(`the owner's support requests fit and pass axe ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    await prepare(page, { text200 });
    await signInAsOwner(page);
    await page.goto("/support-requests");
    for (const { title } of STUDIO_REQUESTS) {
      const card = page.getByRole("button", { name: title });
      await card.click();
      await expect(card).toHaveAttribute("aria-expanded", "true");
    }
    await expect(page.getByRole("link", { name: "Open Ana Example's profile" })).toBeVisible();
    await expect(page.getByText("Page 1 of 2")).toBeVisible();
    expect(await tooWide(page)).toEqual([]);
    await scan(page, "the owner's page");
  });

  test(`the inbox shows a request with its chat, and passes axe ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    const server = await prepare(page, { text200 });
    await signInAsAdmin(page);
    await page.goto("/platform/feedback");
    await expect(page.getByLabel("Read by")).toHaveValue("PlatformAdmin");
    await page.getByRole("button", { name: INBOX[0].title }).click();
    await expect(page.getByText(INBOX[0].guestEmail)).toBeVisible();
    await expect(page.getByRole("cell", { name: "pricing-plans" })).toBeAttached();
    expect(await tooWide(page)).toEqual([]);
    await scan(page, "the inbox");

    // The text needs a reason. The dialog must fit too: its two buttons are how anyone gets out of it.
    await page.getByRole("button", { name: "Read the chat" }).click();
    const dialog = page.getByRole("dialog", { name: "Read this chat?" });
    await dialog.getByRole("button", { name: "Read the chat" }).click();
    await expect(dialog.getByText("Say why in at least 10 characters.")).toBeVisible();
    await scan(page, "the reason", '[role="dialog"]');
    await dialog.getByRole("button", { name: "Cancel" }).scrollIntoViewIfNeeded();
    await expect(dialog.getByRole("button", { name: "Cancel" })).toBeInViewport({ ratio: 1 });
    await dialog.getByLabel("Why do you need to read it?").fill("To see what they looked for.");
    await dialog.getByRole("button", { name: "Read the chat" }).click();
    await expect(dialog).toBeHidden();
    await expect(page.getByRole("list", { name: "The chat" }).getByText(CHAT_LINE)).toBeVisible();
    expect(server.reasons).toEqual([{ reason: "To see what they looked for." }]);
    expect(await tooWide(page)).toEqual([]);
    await scan(page, "the chat");
  });

  test(`the support figures fit and pass axe ${name}`, async ({ page }) => {
    await page.setViewportSize(size);
    await prepare(page, { text200 });
    await signInAsAdmin(page);
    await page.goto("/platform/support-figures");
    await expect(page.getByText("$0.42")).toBeVisible();
    await expect(page.getByRole("img", { name: /Most on 22 Dec: 12 chats\./ })).toBeVisible();
    expect(await tooWide(page)).toEqual([]);
    await scan(page, "the figures");
  });
}
