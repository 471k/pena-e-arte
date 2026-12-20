import { test, expect } from "@playwright/test";
import AxeBuilder from "@axe-core/playwright";
import { collectErrors } from "./consoleErrors";

// SIGNUP-FIXES (20 Dec 2026): the studio sign-up page of a deployed site, read only. This spec never types into the form
// and never presses one of its buttons: on a hosted site that could create a real studio.

test("/register answers 200: ink, its h1, who's signing up, the next button, the legal footer, axe clean @phone", async ({ page }) => {
  // Google's script is answered with nothing, so this checks our page and not Google's list of allowed sites: on a site
  // that isn't on that list (tattooos.co on 20 Dec 2026, localhost) the script writes errors of its own to the console.
  await page.route("https://accounts.google.com/**", (route) => route.fulfill({ contentType: "text/javascript", body: "" }));
  const errors: string[] = collectErrors(page);
  const response = await page.goto("/register");
  expect(response?.status()).toBe(200);

  await expect(page.getByRole("heading", { level: 1 })).toHaveText("Register your studio");
  await expect(page.locator("h1")).toHaveCount(1);
  await expect(page.locator('[data-theme="public-ink"]')).toHaveCount(1);
  const who = page.getByRole("group", { name: "Who's signing up?" });
  await expect(who.getByRole("radio", { name: "I run a studio" })).toBeChecked();
  await expect(who.getByRole("radio", { name: "I'm an independent artist" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Next: your studio" })).toBeVisible();
  for (const name of ["Privacy Policy", "Studio Terms", "Client Terms", "Refund Policy", "Contact"]) {
    await expect(page.getByRole("contentinfo").getByRole("link", { name })).toBeVisible();
  }

  await page.waitForLoadState("networkidle");
  expect(await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth)).toBe(0);
  const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
  expect(results.violations.map((v) => `[${v.id}] ${v.nodes.map((n) => n.target.join(" ")).join(" | ")}`)).toEqual([]);
  expect(errors).toEqual([]);
});
