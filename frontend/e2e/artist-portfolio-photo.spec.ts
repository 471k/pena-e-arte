import { test, expect, type Page } from "@playwright/test";
import { STUDIO_ID, ARTIST_ID, OWNER_TOKEN, mockApiFallback, loginAs } from "./helpers";
import { drawPicture, readPicture, withPhoneDetails } from "./pictures";

// PORTFOLIO-PHOTOS (22 Dec 2026): the portfolio folder is public, so a photo is made smaller and loses its hidden
// details before it is uploaded. artists.test.tsx covers the button and the messages; this reads what is really sent.

const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });

const ARTIST = {
  id: ARTIST_ID, studioId: STUDIO_ID, firstName: "Rafaela", lastName: "Costa", email: "rafaela@tinta-alma.com",
  specializations: ["fineline"], hourlyRate: 80, isActive: true, avatarUrl: null, portfolioImages: [], slug: "rafaela-costa",
  userId: "user-id-artist", createdAt: "2024-01-15T10:00:00.000Z", updatedAt: "2024-06-01T10:00:00.000Z",
};

async function openPortfolio(page: Page) {
  const asked: { contentType: string; sizeBytes: number }[] = [];
  const sent: Buffer[] = [];
  const saved: unknown[] = [];
  await page.addInitScript(() => localStorage.setItem("cookie-consent", "accepted"));
  await mockApiFallback(page);
  await page.route(`**/api/v1/artists/${ARTIST_ID}`, (route) => route.fulfill(json(ARTIST)));
  await page.route(`**/api/v1/artists/${ARTIST_ID}/portfolio-images`, async (route) => {
    saved.push(route.request().postDataJSON());
    await route.fulfill(json(ARTIST));
  });
  await page.route("**/api/v1/files/presign", async (route) => {
    asked.push(route.request().postDataJSON());
    await route.fulfill(json({ uploadUrl: "https://storage.test/put", publicUrl: "https://storage.test/photo.jpg" }));
  });
  await page.route("https://storage.test/**", async (route) => {
    if (route.request().method() === "PUT") sent.push(route.request().postDataBuffer()!);
    await route.fulfill({ status: 200, headers: { "access-control-allow-origin": "*", "access-control-allow-headers": "*", "access-control-allow-methods": "*" } });
  });
  await loginAs(page, OWNER_TOKEN, "owner@tinta-alma.com", /^(?!.*\/login).+/);
  await page.goto(`/artists/${ARTIST_ID}?tab=portfolio`);
  await expect(page.getByText("No portfolio images yet")).toBeVisible();
  return { asked, sent, saved };
}

async function add(page: Page, name: string, mimeType: string, buffer: Buffer) {
  await page.getByRole("button", { name: "Add image" }).click();
  const chooser = page.waitForEvent("filechooser");
  await page.getByRole("menuitem", { name: "Fresh Tattoo" }).click();
  await (await chooser).setFiles({ name, mimeType, buffer });
}

test("a phone photo reaches the public folder smaller, the right way up, and without its place", async ({ page }) => {
  const { asked, sent, saved } = await openPortfolio(page);
  const photo = withPhoneDetails(await drawPicture(page, "image/jpeg", 4000, 3000));
  expect(photo.includes("Exif"), "the test photo has nothing to lose").toBe(true);

  await add(page, "IMG_2041.jpg", "image/jpeg", photo);
  await expect.poll(() => saved.length).toBe(1);

  expect(sent).toHaveLength(1);
  expect(sent[0].includes("Exif")).toBe(false);
  expect(asked).toEqual([expect.objectContaining({ contentType: "image/jpeg", sizeBytes: sent[0].length })]);
  // 4000x3000 on its side (orientation 6) is 3000x4000 to a person, so at most 2400 high.
  const small = await readPicture(page, sent[0], "image/jpeg");
  expect(small).toMatchObject({ width: 1800, height: 2400 });
  expect(small.topLeft[0], "red on top").toBeGreaterThan(200);
  expect(small.bottomLeft[2], "blue below").toBeGreaterThan(200);
});

test("a design on nothing stays see-through; an ordinary PNG becomes a JPEG; a broken file goes nowhere", async ({ page }) => {
  const { asked, sent, saved } = await openPortfolio(page);
  await add(page, "flash.png", "image/png", await drawPicture(page, "image/png", 1000, 1000, true));
  await expect.poll(() => saved.length).toBe(1);
  expect(asked[0].contentType).toBe("image/png");
  expect((await readPicture(page, sent[0], "image/png")).topLeft[3], "the corner is still see-through").toBe(0);

  await add(page, "screenshot.png", "image/png", await drawPicture(page, "image/png", 1000, 500));
  await expect.poll(() => saved.length).toBe(2);
  expect(asked[1].contentType).toBe("image/jpeg");
  expect(await readPicture(page, sent[1], "image/jpeg")).toMatchObject({ width: 1000, height: 500 });

  await add(page, "broken.jpg", "image/jpeg", Buffer.from("not a picture"));
  await expect(page.getByRole("alert").filter({ hasText: "We couldn’t read this picture. Try a JPEG, PNG or WebP." })).toBeVisible();
  expect(asked).toHaveLength(2);
  expect(sent).toHaveLength(2);
});
