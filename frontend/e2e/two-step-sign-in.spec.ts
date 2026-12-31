import { createHmac } from "node:crypto";
import { readFile } from "node:fs/promises";
import { test, expect, type Page } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { OWNER_TOKEN, answerOutsideRequests, loginAs, makeJwt, mockApiFallback } from "./helpers";

// AUTH-SECOND-STEP: two-step sign-in is switched on, used, repaired with a recovery code and switched off in a real browser.
// The API is a stand-in that knows one key and checks codes as the real one does; the test reads the key off the page and
// computes the codes from it, as an authenticator app would. What each page says is in the unit tests.

const json = (body: unknown, status = 200) => ({ status, contentType: "application/json", body: JSON.stringify(body) });
const WCAG_TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"];
const PASSWORD = "Password1!";
const ADMIN_TOKEN = makeJwt("admin", "user-id-admin", "admin@tattooos.co");
const EMAIL = "owner@tinta-alma.com";
// Made up for this test, like the picture: one white pixel.
const KEY = "JBSW Y3DP EHPK 3PXP JBSW Y3DP EHPK 3PXP";
const PIXEL = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=";
const RECOVERY = Array.from({ length: 10 }, (_, i) => `4F7K-9QXM-2B6T-HW${i}Z`);

/** What an authenticator app shows for this key (RFC 6238), `later` half minutes from now. */
function appCode(key: string, later = 0): string {
  const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
  const bits = Array.from(key.replace(/\s/g, ""), (c) => alphabet.indexOf(c).toString(2).padStart(5, "0")).join("");
  const secret = Buffer.from(bits.match(/.{8}/g)!.map((byte) => parseInt(byte, 2)));
  const moment = Buffer.alloc(8);
  moment.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000) + later));
  const hash = createHmac("sha1", secret).update(moment).digest();
  const at = hash[19] & 15;
  return String((hash.readUInt32BE(at) & 0x7fffffff) % 1_000_000).padStart(6, "0");
}

/** The API, with one account. */
async function mockAccount(page: Page, on: boolean, token = OWNER_TOKEN) {
  const account = { on, codes: on ? [...RECOVERY] : [], used: [] as string[] };
  const wrong = (isRecoveryCode: boolean) => json({
    status: 422, code: "TWO_STEP_WRONG_CODE",
    message: isRecoveryCode ? "That recovery code isn't right, or it was used before." : "That code isn't right. Check the time on your phone and try the newest one.",
  }, 422);
  const isRight = ({ code, isRecoveryCode }: { code: string; isRecoveryCode?: boolean }): boolean => {
    if (isRecoveryCode) {
      const at = account.codes.indexOf(code);
      if (at >= 0) account.codes.splice(at, 1);
      return at >= 0;
    }
    const right = !account.used.includes(code) && [-1, 0, 1, 2].some((later) => appCode(KEY, later) === code);
    if (right) account.used.push(code);
    return right;
  };
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await page.route("**/api/v1/auth/sessions", (r) => r.fulfill(json([
    { id: "s-1", device: "Chrome on Windows", signedInAt: "2026-12-20T09:00:00Z", lastActiveAt: "2026-12-26T09:00:00Z", current: true },
  ])));
  await page.route("**/api/v1/auth/two-step", (r) => r.fulfill(json({
    isOffered: true, on: account.on, since: account.on ? "2026-12-26T09:00:00Z" : null, recoveryCodesLeft: account.codes.length,
    canTurnOff: account.on, hasPassword: true,
  })));
  await page.route("**/api/v1/auth/two-step/*", (r) => {
    const body = r.request().postDataJSON() as { proof?: { password: string }; code: string; isRecoveryCode?: boolean };
    const step = new URL(r.request().url()).pathname.split("/").pop();
    if (body.proof && body.proof.password !== PASSWORD) return r.fulfill(json({ status: 422, message: "Incorrect password." }, 422));
    if ((account.on || step === "confirm") && !isRight(body)) return r.fulfill(wrong(body.isRecoveryCode === true));
    if (step === "setup") return r.fulfill(json({ qrCode: PIXEL, key: KEY }));
    account.on = step !== "turn-off";
    account.codes = account.on ? [...RECOVERY] : [];
    return account.on ? r.fulfill(json({ codes: RECOVERY })) : r.fulfill({ status: 204 });
  });
  await page.route("**/api/v1/auth/login", (r) => r.fulfill(json(account.on
    ? { secondStep: { ticket: "a-ticket", expiresInSeconds: 300 } }
    : { accessToken: token, refreshToken: "a-refresh-token", tokenType: "Bearer" })));
  await page.route("**/api/v1/auth/second-step", (r) => {
    const body = r.request().postDataJSON() as { code: string; isRecoveryCode: boolean };
    return r.fulfill(isRight(body) ? json({ accessToken: OWNER_TOKEN, refreshToken: "a-refresh-token", tokenType: "Bearer" }) : wrong(body.isRecoveryCode));
  });
  return account;
}

async function firstStep(page: Page) {
  await page.goto("/login");
  await page.getByLabel("Email").fill(EMAIL);
  await page.getByLabel("Password", { exact: true }).fill(PASSWORD);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await expect(page.getByRole("heading", { level: 1, name: "Enter your code" })).toBeVisible();
}

async function openDevices(page: Page) {
  await loginAs(page, OWNER_TOKEN, EMAIL, /\/dashboard/);
  await page.goto("/account/devices");
}

/** Nothing runs past the screen, on a small phone with ordinary and with double-size text, and axe finds nothing. */
async function expectItFits(page: Page, what: string) {
  const before = page.viewportSize()!;
  for (const [width, text] of [[1280, "100%"], [390, "100%"], [320, "100%"], [320, "200%"]] as const) {
    await page.setViewportSize({ width, height: 800 });
    await page.evaluate((size) => { document.documentElement.style.setProperty("font-size", size, "important"); }, text);
    // Polled: the page's own scripts answer a new size a moment later.
    await expect.poll(() => page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth),
      { message: `${what}: sideways at ${width}px with ${text} text` }).toBeLessThanOrEqual(0);
  }
  await page.evaluate(() => { document.documentElement.style.removeProperty("font-size"); });
  await page.setViewportSize(before);
  const { violations } = await new AxeBuilder({ page }).withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`), what).toEqual([]);
}

test("an owner turns it on, saves the codes, and turns it off again", async ({ page }) => {
  const account = await mockAccount(page, false);
  await openDevices(page);
  await page.getByRole("button", { name: "Turn on" }).click();
  await expectItFits(page, "who are you");
  await page.getByLabel("Your password").fill(PASSWORD);
  await page.getByRole("button", { name: "Continue" }).click();

  await expect(page.getByRole("img", { name: "QR code for your authenticator app" })).toBeVisible();
  await expectItFits(page, "connect your app");
  const key = await page.getByTestId("two-step-key").innerText();
  await page.getByLabel("Code from your app").fill(appCode(key));
  await page.getByRole("button", { name: "Connect" }).click();

  await expect(page.getByRole("list", { name: "Recovery codes" }).getByRole("listitem")).toHaveText(RECOVERY);
  await expectItFits(page, "recovery codes");
  const download = page.waitForEvent("download");
  await page.getByRole("button", { name: "Download" }).click();
  const file = await download;
  expect(file.suggestedFilename()).toBe("tattooos-recovery-codes.txt");
  const saved = await readFile(await file.path(), "utf8");
  for (const code of RECOVERY) expect(saved).toContain(code);
  await page.getByLabel("I've saved these codes").check();
  await page.getByRole("button", { name: "Done" }).click();

  await expect(page.getByText("Two-step sign-in is on. Your other devices were signed out.")).toBeVisible();
  await expect(page.getByText("10 recovery codes left.")).toBeVisible();
  await expectItFits(page, "it is on");
  expect(account.on).toBe(true);

  await page.getByRole("button", { name: "Turn off two-step sign-in" }).click();
  await page.getByLabel("Your password").fill(PASSWORD);
  await page.getByLabel("Code from your app").fill(appCode(key, 1));
  await expectItFits(page, "turning it off");
  await page.getByRole("button", { name: "Turn off", exact: true }).click();
  await expect(page.getByText("Two-step sign-in is off.")).toBeVisible();
  expect(account).toMatchObject({ on: false, codes: [] });
});

test("signing in takes the code, says when it is wrong, and works with the keyboard alone", async ({ page }) => {
  await mockAccount(page, true);
  await firstStep(page);
  const field = page.getByLabel("Code", { exact: true });
  await expect(field).toBeFocused();
  await expectItFits(page, "the second step");

  await page.keyboard.type("000000");
  await expect(page.getByRole("alert")).toHaveText("That code isn't right. Check the time on your phone and try the newest one.");
  await expect(field).toBeFocused();
  await expect(field).toHaveValue("");
  await expectItFits(page, "a wrong code");

  await field.focus();
  await page.keyboard.type(appCode(KEY));
  await expect(page).toHaveURL(/\/dashboard/);
});

test("without the phone, a recovery code signs in once, and loading the page again starts over", async ({ page }) => {
  const account = await mockAccount(page, true);
  await firstStep(page);
  await page.getByRole("button", { name: "Use a recovery code instead" }).click();
  await expectItFits(page, "a recovery code");
  await page.reload();
  await expect(page.getByRole("heading", { level: 1, name: "Sign in" })).toBeVisible();

  await firstStep(page);
  await page.getByRole("button", { name: "Use a recovery code instead" }).click();
  await page.getByLabel("Recovery code").fill(RECOVERY[3]);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await expect(page).toHaveURL(/\/dashboard/);
  expect(account.codes).toHaveLength(9);
  expect(account.codes).not.toContain(RECOVERY[3]);
});

test("an admin who has to set it up is led to it, does it, and goes on", async ({ page }) => {
  const account = await mockAccount(page, false, ADMIN_TOKEN);
  let renewed = 0;
  // As the API does it: what the admin's area asks for is refused until the session has passed the step.
  await page.route("**/api/v1/platform/**", (r) => r.fulfill(renewed > 0
    ? json([])
    : json({ status: 403, code: "SECOND_STEP_REQUIRED", message: "Admins need two-step sign-in. It takes about two minutes." }, 403)));
  await page.route("**/api/v1/auth/two-step", (r) => r.fulfill(json({
    isOffered: true, on: account.on, since: account.on ? "2026-12-26T09:00:00Z" : null, recoveryCodesLeft: account.codes.length,
    canTurnOff: false, hasPassword: true, isRequired: true,
  })));
  await page.route("**/api/v1/auth/refresh", (r) => {
    renewed++;
    return r.fulfill(json({ accessToken: ADMIN_TOKEN, refreshToken: "a-newer-token", tokenType: "Bearer" }));
  });
  await page.goto("/login");
  await page.getByLabel("Email").fill("admin@tattooos.co");
  await page.getByLabel("Password", { exact: true }).fill(PASSWORD);
  await page.getByRole("button", { name: "Sign in", exact: true }).click();
  await expect(page).toHaveURL(/\/account\/devices/);

  const sentence = page.getByText("Admins need two-step sign-in. It takes about two minutes.");
  await expect(sentence).toBeVisible();
  await expectItFits(page, "an admin has to set it up");
  await page.getByRole("button", { name: "Set it up" }).click();
  await expect(page.getByRole("button", { name: "Turn on" })).toBeFocused();
  await page.keyboard.press("Enter");
  await page.getByLabel("Your password").fill(PASSWORD);
  await page.keyboard.press("Enter");
  await page.getByLabel("Code from your app").fill(appCode(await page.getByTestId("two-step-key").innerText()));
  const before = renewed;
  await page.getByRole("button", { name: "Connect" }).click();
  await expect(page.getByRole("list", { name: "Recovery codes" })).toBeVisible();
  await expect.poll(() => renewed).toBe(before + 1);
  await page.getByLabel("I've saved these codes").check();
  await page.getByRole("button", { name: "Done" }).click();
  await expect(sentence).toBeHidden();
  await expect(page.getByRole("button", { name: "Turn off two-step sign-in" })).toBeHidden();
});

test("an admin switches it off for an owner", async ({ page }) => {
  await answerOutsideRequests(page);
  await mockApiFallback(page);
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  const owner = { on: true, reasons: [] as string[] };
  await page.route("**/api/v1/platform/studios/search", (r) => r.fulfill(json({ items: [], totalCount: 0, unfilteredCount: 0, page: 1, pageSize: 25 })));
  await page.route("**/api/v1/studios/s-1", (r) => r.fulfill(json({
    id: "s-1", name: "Tinta Alma", slug: "tinta-alma", ownerEmail: EMAIL, city: "Tirana", country: "Albania", status: "Active",
    createdAt: "2026-06-01T09:00:00Z", isPublished: true, timezone: "Europe/Tirane", countryCode: "AL", currency: "EUR",
  })));
  await page.route("**/api/v1/platform/studios/s-1/summary", (r) => r.fulfill(json({
    ownerEmail: EMAIL, ownerDisplayName: "Ana Alma", artistCount: 2, clientCount: 10, appointmentCount: 20, recentRefunds: [],
    ownerTwoStep: { on: owner.on, since: owner.on ? "2026-12-20T12:00:00Z" : null, canTurnOff: owner.on },
  })));
  await page.route("**/api/v1/platform/studios/s-1/owner-two-step/turn-off", (r) => {
    owner.reasons.push((r.request().postDataJSON() as { reason: string }).reason);
    owner.on = false;
    return r.fulfill({ status: 204 });
  });
  await loginAs(page, ADMIN_TOKEN, "admin@tattooos.co", /^(?!.*\/login).+/);
  await page.goto("/platform/studios/s-1");

  await page.getByRole("button", { name: "Switch off for the owner" }).click();
  const reason = page.getByRole("textbox", { name: "Reason" });
  await expect(reason).toBeFocused();
  // The words and buttons of this one block: the rest of the page has its own tests.
  const block = page.locator("form", { has: reason });
  const before = page.viewportSize()!;
  for (const [width, text] of [[390, "100%"], [320, "100%"], [320, "200%"]] as const) {
    await page.setViewportSize({ width, height: 800 });
    await page.evaluate((size) => { document.documentElement.style.setProperty("font-size", size, "important"); }, text);
    expect(await block.evaluate((form) => form.scrollWidth - form.clientWidth), `the form at ${width}px with ${text} text`).toBeLessThanOrEqual(0);
    const box = (await block.boundingBox())!;
    expect(box.x + box.width, `the form's edge at ${width}px with ${text} text`).toBeLessThanOrEqual(width);
  }
  await page.evaluate(() => { document.documentElement.style.removeProperty("font-size"); });
  await page.setViewportSize(before);
  const { violations } = await new AxeBuilder({ page }).include("form").withTags(WCAG_TAGS).analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`)).toEqual([]);

  await reason.fill("Lost phone, called the studio");
  await page.keyboard.press("Enter");
  await expect(page.getByText("Two-step sign-in is off for the owner of Tinta Alma.")).toBeVisible();
  await expect(page.getByRole("button", { name: "Switch off for the owner" })).toBeHidden();
  expect(owner.reasons).toEqual(["Lost phone, called the studio"]);
});
