import { test, expect, type Locator, type Page, type Request } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import {
  STUDIO_ID, OWNER_TOKEN, answerOutsideRequests, loginAs, mockApiFallback, mockHomeRows, mockPublicStudio,
} from "./helpers";

// SUPPORT-ASSISTANT 16.2 (24 Dec 2026): the conversation in the help window, from the question to the page it leads to.
// The server's answers are made up here; every state on its own is the unit tests' part (AssistantChat.test.tsx).

const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const DESKTOP = { width: 1280, height: 800 };
const PHONE = { width: 390, height: 844 };
const CLIENT_ID = "7f3a1c52-0000-4000-8000-000000000001";
const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const STUDIO = {
  id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41, longitude: 19,
  showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null, isSolo: false,
  isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
  trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
};
const span = (text: string, bold = false, link: string | null = null) => ({ text, bold, link });
const reply = (more: object = {}) => ({
  id: "m1", outcome: "answered", reply: null, suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false, offersStudio: false, sources: [], createdAt: "2026-12-24T12:00:00Z",
  blocks: [], ...more,
});
const HOW_TO = reply({
  blocks: [
    { kind: "paragraph", items: [[span("Sure.")]] },
    { kind: "steps", items: [[span("Open "), span("Clients", true, "/clients"), span(".")], [span("Pick "), span("New Client", true), span(".")], [span("Fill in the name and save.")]] },
    { kind: "paragraph", items: [[span("Want me to show you where it is?")]] },
  ],
  sources: [{ articleId: "owner-clients-list", title: "Manage your clients" }], suggestedRoute: "/clients", suggestedTarget: "new-client",
});
const NO_ANSWER = reply({
  id: "m2", outcome: "no-answer", reply: "noAnswer", handoff: true,
  blocks: [{ kind: "paragraph", items: [[span("Hmm, I don't have a good answer for that one, and I'd rather not guess. Want me to pass it to a person?")]] }],
});

const chatWindow = (page: Page): Locator => page.getByRole("dialog", { name: "TattooOS assistant" });
const box = (page: Page): Locator => page.getByRole("textbox", { name: "Ask me anything about the app" });

async function prepare(page: Page, { guest = false, notice = false, answers = [HOW_TO, NO_ANSWER] as object[] } = {}): Promise<Request[]> {
  const asked: Request[] = [];
  if (!notice) await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json(STUDIO)));
  await mockHomeRows(page);
  await mockPublicStudio(page);
  const base = guest ? "support/guest" : "support";
  await page.route(`**/api/v1/${base}/config`, (route) =>
    route.fulfill(json({ assistantEnabled: true, screenshotsEnabled: false, guestRequestsEnabled: false })));
  await page.route(`**/api/v1/${base}/conversations`, (route) =>
    route.fulfill(json({ id: "chat-1", sessionToken: guest ? "token-of-this-test" : null, greeting: "" }, 201)));
  await page.route(`**/api/v1/${base}/conversations/*/messages`, (route) => {
    asked.push(route.request());
    return route.fulfill(json(answers[Math.min(asked.length, answers.length) - 1]));
  });
  await page.route(`**/api/v1/${base}/messages/*/feedback`, (route) => { asked.push(route.request()); return route.fulfill({ status: 204 }); });
  return asked;
}
const signIn = (page: Page): Promise<void> => loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);

async function openChat(page: Page): Promise<Locator> {
  await page.getByRole("button", { name: "Open help" }).click();
  await expect(box(page)).toBeVisible();
  return chatWindow(page);
}
async function ask(page: Page, text: string): Promise<void> {
  await box(page).fill(text);
  await box(page).press("Enter");
}

test("asks, reads, opens the article, is shown the place, votes and reaches a person", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  const asked = await prepare(page);
  await signIn(page);
  await page.goto(`/clients/${CLIENT_ID}`);
  const chat = await openChat(page);
  await expect(chat).toContainText("I'm an AI, not a person.");
  await expect(chat.getByRole("list", { name: "Questions to start with" }).getByRole("button")).toHaveCount(4);

  await ask(page, "how do i add a client");
  await expect(chat.getByRole("listitem").filter({ hasText: "Fill in the name and save." })).toBeVisible();
  expect(asked[0].postDataJSON()).toEqual({ text: "how do i add a client", route: "/clients/:id" });
  expect(asked[0].url() + asked[0].postData()!).not.toContain(CLIENT_ID);

  await chat.getByRole("button", { name: "Manage your clients" }).click();
  const help = page.getByRole("dialog", { name: "Help" });
  await expect(help.getByRole("heading", { name: "Manage your clients" })).toBeFocused();
  await help.getByRole("button", { name: "Back to the chat" }).click();

  await chat.getByRole("button", { name: "Show me" }).click();
  await expect(page).toHaveURL(/\/clients$/);
  const target = page.locator('[data-support-target="new-client"]');
  await expect(target).toHaveAttribute("data-support-shown", "");
  // Asked until it holds: an empty list swaps this button for another one once it has loaded, and the outline follows it.
  await expect(target).toHaveCSS("outline-style", "solid");
  await expect(target).not.toHaveAttribute("data-support-shown", { timeout: 9_000 });

  // The window lay over the button it showed, so it stepped aside. The chat is as it was.
  if (!(await chat.isVisible())) await openChat(page);
  await chat.getByRole("button", { name: "Helpful", exact: true }).click();
  await expect(chat.getByRole("button", { name: "Helpful", exact: true })).toHaveAttribute("aria-pressed", "true");
  await expect.poll(() => asked.at(-1)!.url()).toMatch(/\/support\/messages\/m1\/feedback$/);

  await ask(page, "what colour is the moon");
  await chat.getByRole("button", { name: "Send it to a person" }).click();
  await expect(page.getByRole("dialog", { name: "Talk to a person" }).getByLabel("Message")).toHaveValue("what colour is the moon");
});

test("with the keyboard only", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await prepare(page);
  await signIn(page);
  await page.goto("/payments");
  await expect(page.getByRole("button", { name: "Open help" })).toBeVisible();
  await page.keyboard.press("Shift+?");
  await expect(box(page)).toBeFocused();
  await page.keyboard.type("how do i add a client");
  await page.keyboard.press("Enter");
  const chat = chatWindow(page);
  await expect(chat.getByRole("button", { name: "Show me" })).toBeVisible();
  // Backwards from the box: Not helpful, Helpful, Show me.
  for (const name of ["Not helpful", "Helpful", "Show me"]) {
    await page.keyboard.press("Shift+Tab");
    await expect(chat.getByRole("button", { name, exact: true })).toBeFocused();
  }
  await page.keyboard.press("Enter");
  await expect(page).toHaveURL(/\/clients$/);
  await page.getByRole("button", { name: /^(Open|Close) help$/ }).focus();
  if (!(await chat.isVisible())) await page.keyboard.press("Enter");
  await box(page).focus();
  await page.keyboard.press("Escape");
  await expect(chat).toHaveCount(0);
});

/** Tab, or Shift+Tab, until the control has the focus: what somebody without a mouse does. */
async function tabTo(page: Page, control: Locator, key: "Tab" | "Shift+Tab" = "Tab"): Promise<void> {
  for (let i = 0; i < 40; i++) {
    if (await control.evaluate((el) => el === document.activeElement).catch(() => false)) return;
    await page.keyboard.press(key);
  }
  await expect(control, "reached with the keyboard").toBeFocused();
}

test("the whole way with the keyboard only: the button, a question, a person, and back", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  await prepare(page, { answers: [NO_ANSWER] });
  const sent: unknown[] = [];
  await page.route("**/api/v1/feedback/mine*", (route) => route.fulfill(json([])));
  await page.route("**/api/v1/support/requests", (route) => {
    sent.push(route.request().postDataJSON());
    return route.fulfill(json({ id: "1a2b3c4d-0000-4000-8000-000000000000", reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" }, 201));
  });
  await signIn(page);
  await page.goto("/payments");
  const button = page.getByRole("button", { name: "Open help" });
  await expect(button).toBeVisible();
  await tabTo(page, button, "Shift+Tab");
  await page.keyboard.press("Enter");
  await expect(box(page)).toBeFocused();

  await page.keyboard.type("what colour is the moon");
  await page.keyboard.press("Enter");
  const pass = chatWindow(page).getByRole("button", { name: "Send it to a person" });
  await expect(pass).toBeVisible();
  await tabTo(page, pass, "Shift+Tab");
  await page.keyboard.press("Enter");

  const form = page.getByRole("dialog", { name: "Talk to a person" });
  await expect(form.getByLabel("Message")).toHaveValue("what colour is the moon");
  await tabTo(page, form.getByLabel("What's it about?"));
  await page.keyboard.type("Something else");
  await tabTo(page, form.getByRole("button", { name: "Send message" }));
  await page.keyboard.press("Enter");
  await expect(form.getByText(/^Sent\./)).toBeVisible();
  expect(sent).toHaveLength(1);

  await page.keyboard.press("Escape");
  await expect(form).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Open help" })).toBeFocused();
});

test("on a phone the chat fills the screen, leaves room for the box, and Show me closes it first", async ({ page }) => {
  await page.setViewportSize(PHONE);
  await prepare(page);
  await signIn(page);
  const chat = await openChat(page);
  expect(await chat.boundingBox()).toEqual({ x: 0, y: 0, ...PHONE });
  await ask(page, "how do i add a client");
  await expect(chat.getByText("Want me to show you where it is?")).toBeInViewport();
  const send = (await chat.getByRole("button", { name: "Send" }).boundingBox())!;
  expect(send.y + send.height).toBeLessThanOrEqual(PHONE.height);
  await chat.getByRole("button", { name: "Show me" }).click();
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await expect(page.locator('[data-support-target="new-client"]')).toHaveAttribute("data-support-shown", "");
});

test("a hostile answer does nothing and stays inside the window", async ({ page }) => {
  await page.setViewportSize(PHONE);
  const dialogs: string[] = [];
  page.on("dialog", (dialog) => { dialogs.push(dialog.message()); void dialog.dismiss(); });
  await prepare(page, {
    answers: [reply({
      suggestedRoute: "//evil.example",
      blocks: [
        { kind: "paragraph", items: [[span("press", false, "javascript:alert(1)"), span(" or "), span("here", false, "//evil.example"), span('<img src=x onerror="alert(2)">')]] },
        { kind: "bullets", items: [[span("a".repeat(400))]] },
      ],
    })],
  });
  await signIn(page);
  const chat = await openChat(page);
  await ask(page, "x");
  const log = chat.getByRole("log");
  await expect(log).toContainText('<img src=x onerror="alert(2)">');
  await expect(log.locator("a, img, script")).toHaveCount(0);
  await expect(chat.getByRole("button", { name: "Show me" })).toHaveCount(0);
  expect(await chat.evaluate((el) => Array.from(el.querySelectorAll("*")).every((e) => e.getBoundingClientRect().right <= window.innerWidth + 1))).toBe(true);
  expect(dialogs).toEqual([]);
});

test("a visitor chats only after the cookie notice, and the token stays in the tab", async ({ page }) => {
  await page.setViewportSize(DESKTOP);
  const asked = await prepare(page, { guest: true, notice: true });
  await page.goto("/pricing");
  await page.getByRole("button", { name: "Open help" }).click();
  await expect(page.getByText("Accept the cookie notice to chat.")).toBeVisible();
  expect(await page.evaluate(() => sessionStorage.getItem("tattooos:support-session"))).toBeNull();
  await page.getByRole("button", { name: "Got it" }).click();

  await ask(page, "what does it cost");
  await expect(chatWindow(page).getByText("Sure.")).toBeVisible();
  expect(asked[0].headers()["x-support-session"]).toBe("token-of-this-test");
  expect(asked[0].url()).not.toContain("token");
  expect(await page.evaluate(() => [sessionStorage.getItem("tattooos:support-session"), JSON.stringify(localStorage).includes("token-of-this-test")]))
    .toEqual(["token-of-this-test", false]);
});

const PAGES = [
  { name: "a signed-in page", path: "/payments", guest: false }, { name: "an ink page", path: "/discover", guest: true },
  { name: "a light public page", path: "/contact", guest: true },
];
for (const { name, path, guest } of PAGES) {
  for (const size of [DESKTOP, PHONE]) {
    test(`axe finds nothing in the chat on ${name} at ${size.width}px, empty, answered and without an answer`, async ({ page }) => {
      await page.setViewportSize(size);
      await prepare(page, { guest });
      if (!guest) await signIn(page);
      await page.goto(path);
      const scan = async (what: string): Promise<void> => {
        const { violations } = await new AxeBuilder({ page }).include('section[role="dialog"]').withTags(WCAG_TAGS).analyze();
        expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`), what).toEqual([]);
      };
      const chat = await openChat(page);
      await expect(chat.getByRole("list", { name: "Questions to start with" })).toBeVisible();
      await scan("empty");
      await ask(page, "how do i add a client");
      await chat.getByRole("button", { name: "Helpful", exact: true }).click();
      await scan("answered");
      await ask(page, "what colour is the moon");
      await expect(chat.getByRole("button", { name: "Send it to a person" })).toBeVisible();
      await scan("no answer");
    });
  }
}
