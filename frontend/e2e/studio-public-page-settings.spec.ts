import AxeBuilder from "@axe-core/playwright";
import { test, expect, type Page } from "@playwright/test";
import { OWNER_TOKEN, mockApiFallback, mockStudioSettings, openStudioSettings, loginAs } from "./helpers";
import { drawPicture, readPicture, withPhoneDetails } from "./pictures";

// STUDIO-PAGE step 3 (22 Dec 2026): Studio Settings, "Public page". The card's words and states are unit-tested in
// PublicPageCard.test.tsx, where jsdom can't open a picture. Here a real browser makes the picture smaller, and the
// test reads what is actually sent: no place in it, the right way up, the right size.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

interface Sent { presign: { objectKey: string; contentType: string; sizeBytes: number }; body: Buffer }

async function openSettings(page: Page) {
  const sent: Sent[] = [];
  const saved: unknown[] = [];
  let presign: Sent["presign"] | undefined;
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await mockStudioSettings(page);
  await page.route("**/api/v1/studios/me/public-page", async (route) => {
    if (route.request().method() === "GET") {
      return route.fulfill(json({ slug: "tinta-alma", description: null, coverImageUrl: null, logoUrl: null }));
    }
    const body = route.request().postDataJSON();
    saved.push(body);
    return route.fulfill(json({ slug: "tinta-alma", ...body }));
  });
  await page.route("**/api/v1/files/presign", async (route) => {
    presign = route.request().postDataJSON() as Sent["presign"];
    await route.fulfill(json({ uploadUrl: "https://storage.test/put", publicUrl: "https://storage.test/picture" }));
  });
  await page.route("https://storage.test/**", async (route) => {
    if (route.request().method() === "PUT") sent.push({ presign: presign!, body: route.request().postDataBuffer()! });
    await route.fulfill({ status: 200, headers: { "access-control-allow-origin": "*", "access-control-allow-headers": "*", "access-control-allow-methods": "*" } });
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await openStudioSettings(page, "public-page");
  await expect(page.getByRole("button", { name: "Upload cover photo" })).toBeVisible();
  return { sent, saved };
}

test("a phone photo is sent smaller, the right way up, and without the place it was taken", async ({ page }) => {
  const { sent, saved } = await openSettings(page);
  // Red left half, blue right half, 3000×1500, marked "turn a quarter to the right": people see it 1500×3000, red on top.
  const photo = withPhoneDetails(await drawPicture(page, "image/jpeg", 3000, 1500));
  expect(photo.includes("Exif"), "the test photo has nothing to lose").toBe(true);
  expect(await readPicture(page, photo, "image/jpeg")).toMatchObject({ width: 1500, height: 3000 });

  await page.getByTestId("public-page-cover-input").setInputFiles({ name: "IMG_2041.jpg", mimeType: "image/jpeg", buffer: photo });
  await expect(page.getByRole("img", { name: "Your cover photo" })).toBeVisible();
  expect(sent, "nothing goes anywhere before Save").toEqual([]);

  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect(page.getByText("Saved", { exact: true })).toBeVisible();

  expect(sent).toHaveLength(1);
  const { presign, body } = sent[0];
  expect(presign).toEqual({ objectKey: "portfolio/studio/cover", contentType: "image/jpeg", sizeBytes: body.length });
  expect(body.includes("Exif")).toBe(false);
  const picture = await readPicture(page, body, "image/jpeg");
  expect(picture).toMatchObject({ width: 1000, height: 2000 });
  expect(picture.topLeft[0], "red on top").toBeGreaterThan(200);
  expect(picture.bottomLeft[2], "blue below").toBeGreaterThan(200);
  expect(saved).toEqual([{ description: "", logoUrl: null, coverImageUrl: "https://storage.test/picture" }]);
});

test("a logo keeps its see-through background, at most 512 pixels; a broken file is refused", async ({ page }) => {
  const { sent } = await openSettings(page);
  const input = page.getByTestId("public-page-logo-input");
  await input.setInputFiles({ name: "logo.png", mimeType: "image/png", buffer: Buffer.from("not a picture") });
  await expect(page.getByRole("alert").filter({ hasText: "We couldn’t read this picture. Try a JPEG, PNG or WebP." })).toBeVisible();

  await input.setInputFiles({ name: "logo.png", mimeType: "image/png", buffer: await drawPicture(page, "image/png", 1200, 900, true) });
  await expect(page.getByRole("img", { name: "Your logo" })).toBeVisible();
  const { violations } = await new AxeBuilder({ page }).include("[data-testid='public-page-card']").analyze();
  expect(violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.html).join(" ")}`)).toEqual([]);

  await page.getByRole("button", { name: "Save", exact: true }).click();
  await expect.poll(() => sent.length).toBe(1);
  expect(sent[0].presign).toMatchObject({ objectKey: "portfolio/studio/logo", contentType: "image/png" });
  const logo = await readPicture(page, sent[0].body, "image/png");
  expect(logo).toMatchObject({ width: 512, height: 384 });
  expect(logo.topLeft[3], "the corner is still see-through").toBe(0);
});
