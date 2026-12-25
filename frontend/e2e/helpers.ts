import type { Page } from "@playwright/test";

// Shared JWT/mock helpers extracted from critical-path.spec.ts and
// my-studios-kebab-menu.spec.ts so new specs (accessibility.spec.ts, etc.) don't
// re-derive the same fake-token plumbing a third time.

export const STUDIO_ID = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
export const ARTIST_ID = "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb";
export const CLIENT_ID = "cccccccc-cccc-cccc-cccc-cccccccccccc";
export const APPT_ID   = "dddddddd-dddd-dddd-dddd-dddddddddddd";
export const PAYMENT_ID = "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee";

// The decodeToken() utility reads the MS role claim key from the JWT payload.
export const MS_ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

export function makeJwt(
  role: string, sub: string, email: string, tenantId: string = STUDIO_ID, more: Record<string, string> = {},
): string {
  const header  = Buffer.from(JSON.stringify({ alg: "HS256", typ: "JWT" })).toString("base64");
  const payload = Buffer.from(
    JSON.stringify({
      sub,
      email,
      given_name: email.split("@")[0],
      tenant_id: tenantId,
      [MS_ROLE_CLAIM]: role,
      exp: Math.floor(Date.now() / 1000) + 3600,
      ...more,
    }),
  ).toString("base64");
  return `${header}.${payload}.fakesig`;
}

export const OWNER_TOKEN  = makeJwt("owner",  "user-id-owner",  "owner@tinta-alma.com");
export const CLIENT_TOKEN = makeJwt("client", "user-id-client", "ana@example.com");
export const ARTIST_TOKEN = makeJwt("artist", "user-id-artist", "rafaela@tinta-alma.com");

export async function mockAuthLogin(page: Page, token: string) {
  await page.route("**/api/v1/auth/login", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ accessToken: token, tokenType: "Bearer" }),
    });
  });
}

/**
 * The sign-in pages load Google's script from the internet (every page did until 22 Dec 2026), and
 * `waitForLoadState("networkidle")` waits for it: a slow answer failed a test that has nothing to do with it. This answers every outside
 * address with an empty script. Call it before the other mocks: Playwright asks the newest route first.
 */
export async function answerOutsideRequests(page: Page) {
  await page.route(/^https:\/\//, (route) => route.fulfill({ status: 200, contentType: "text/javascript", body: "" }));
}

/**
 * Registers a catch-all fallback for every /api/v1/* call before any page-specific
 * mocks. Playwright runs the most-recently-registered matching route first, so
 * routes registered after this one (the specific per-page mocks) take priority —
 * this only answers whatever a page/layout calls that a test didn't bother mocking
 * explicitly (nav badge counts, secondary widgets, etc.), so pages render into a
 * real, non-loading state instead of hanging on an unmocked fetch.
 *
 * GETs resolve to an empty array — safe for both list endpoints (renders an empty
 * list) and single-object endpoints (optional-chaining reads come back `undefined`,
 * which every component here already treats as "not loaded" rather than crashing).
 * Everything else resolves to an empty object so a mutation call doesn't hang.
 */
export async function mockApiFallback(page: Page) {
  await page.route("**/api/v1/**", async (route) => {
    const method = route.request().method();
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: method === "GET" ? "[]" : "{}",
    });
  });
  // Registered after the catch-all above so it wins (Playwright runs the most-recently
  // registered matching route first). Without this, the generic `[]` fallback reads as
  // a truthy-but-property-less object to useOnboardingTour's `!status.hasCompletedTour`
  // check, which evaluates to "not completed" and auto-launches the full-screen
  // OnboardingTour overlay — its `fixed inset-0 z-[1200]` backdrop then blocks every
  // subsequent click in the test, which is what happened here before this fix.
  await page.route("**/api/v1/onboarding/tour-status*", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ hasCompletedTour: true }),
    });
  });
  // No policy notice (PRIVACY-NOTICE): `[]` isn't one, and the server answers 204 when there is none.
  await page.route("**/api/v1/policy-notice", (route) => route.fulfill({ status: 204 }));
  // Studio Settings' "Booking start times" card reads an object; `[]` has none of its fields.
  await page.route("**/api/v1/studios/me/booking-settings", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify(route.request().method() === "GET"
        ? { slotStepMinutes: null, allowedStepMinutes: [15, 30, 60] }
        : {}),
    });
  });
}

/** The public studio fixture (`GET /public/studios/tinta-alma`): one studio with one artist, the shape
 *  StudioPortfolioPage and EmbedPage read. Under mockApiFallback alone that request gets `[]`, so both pages
 *  rendered React Router's error page instead of the real page (LP3). */
export const PUBLIC_STUDIO_FIXTURE = {
  studioId: STUDIO_ID,
  name: "Tinta & Alma Tattoo Collective",
  slug: "tinta-alma",
  city: "Tirana",
  latitude: 41.3275,
  longitude: 19.8187,
  description: "Five artists, one studio.",
  // STUDIO-PAGE (22 Dec 2026): a cover, a logo, card photos, a week of hours and a closure, so the scans see every part
  // of the page. The pictures are the site's own files: nothing leaves the host.
  coverImageUrl: "/images/home/engraved-plate-480.webp",
  logoUrl: "/icons/icon-192.png",
  phoneNumber: "+355 69 123 4567",
  averageRating: 4.8,
  reviewCount: 12,
  galleryImages: ["/images/home/engraved-plate-480.webp"],
  artists: [{
    artistId: ARTIST_ID, name: "Rafaela Costa", slug: "rafaela-costa", bio: "Fine line and botanicals.",
    profileImageUrl: null, specializations: ["Fine line"], averageRating: 4.9, reviewCount: 8,
    previewImages: ["/images/home/engraved-plate-480.webp"],
  }, {
    artistId: "a2a2a2a2-0000-4000-8000-000000000002", name: "Luan Hoxha", slug: "luan-hoxha", bio: null,
    profileImageUrl: null, specializations: ["blackwork", "geometric", "realism", "japanese"], averageRating: null, reviewCount: 0,
    previewImages: ["/images/home/engraved-plate-480.webp", "/images/home/engraved-plate-480.webp"],
  }],
  showBookingCta: true,
  socialLinks: [{ platform: "Instagram", handle: "tintaalma", isVerified: true, profileUrl: "https://www.instagram.com/tintaalma" }],
  hours: [1, 2, 3, 4, 5, 6].map((dayOfWeek) => ({ dayOfWeek, startTime: "10:00:00", endTime: dayOfWeek === 6 ? "15:00:00" : "19:00:00", isOpen: true })),
  upcomingClosures: [{ startDate: "2026-12-24", endDate: "2026-12-26" }],
  timezone: "Europe/Tirane",
  showPlatformBranding: true,
  addressLine1: null,
  addressLine2: null,
  postalCode: null,
  currency: "EUR",
  countryCode: "AL",
} as const;

/** A second artist for the signed-in booking form (`GET /artists`): with only one it doesn't ask who (STUDIO-ARTIST-BOOK). */
export const SECOND_ARTIST = { id: "a2a2a2a2-0000-4000-8000-000000000002", firstName: "Luan", lastName: "Hoxha", email: "luan@tinta-alma.com", specializations: [], isActive: true };

/** Who can be booked, as the signed-out form asks for them (`GET /public/studios/tinta-alma/booking/artists`). */
export const PUBLIC_BOOKING_ARTISTS_FIXTURE = PUBLIC_STUDIO_FIXTURE.artists.map(({ artistId, name, specializations }) => ({
  artistId, name, specializations, avatarUrl: null, hourlyRate: null,
}));

export const PUBLIC_SERVICES_FIXTURE = [
  { id: "svc-small", name: "Small tattoo", description: "Up to 5 cm, one colour.", durationMinutes: 60, price: 80, depositAmount: 20 },
  { id: "svc-sleeve", name: "Full sleeve session", description: null, durationMinutes: 360, price: 450, depositAmount: null },
  { id: "svc-consult", name: "Consultation", description: null, durationMinutes: 30, price: 0, depositAmount: 0 },
];

/** Tuesday 22 December 2026, 13:00 in Tirana: the fixture studio is open, and its closure is two days away. The studio
 *  page shows a status, weekdays and closure dates, so every test that opens it pins the clock here. */
export const STUDIO_PAGE_NOW = new Date("2026-12-22T12:00:00Z");

/** 23 December, 10:00 in Tirana. */
export const NEXT_OPEN_TIME = "2026-12-23T09:00:00Z";

/** The studio and artist pages' services, deposit rule, next open time and lek rate, with the clock pinned. Call after
 *  mockApiFallback. */
export async function mockStudioPageExtras(page: Page) {
  const json = (value: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(value) });
  await page.clock.setFixedTime(STUDIO_PAGE_NOW);
  await page.route("**/api/v1/public/studios/tinta-alma/booking/services", (route) => route.fulfill(json(PUBLIC_SERVICES_FIXTURE)));
  await page.route("**/api/v1/public/studios/tinta-alma/booking/deposit-rule", (route) =>
    route.fulfill(json({ amountFixed: null, amountPercent: 20 })));
  await page.route("**/api/v1/public/studios/tinta-alma/booking/available-slots*", (route) =>
    route.fulfill(json({ slots: [], nextAvailable: NEXT_OPEN_TIME })));
  await page.route("**/api/v1/public/exchange-rates/eur-all", (route) =>
    route.fulfill(json({ rate: 93.4, rateDate: "2026-12-21", source: "Bank of Albania", isStale: false })));
}

/** Serves PUBLIC_STUDIO_FIXTURE and what its page loads beside it. Call after mockApiFallback, so these routes win. */
export async function mockPublicStudio(page: Page) {
  await mockStudioPageExtras(page);
  await page.route("**/api/v1/public/studios/tinta-alma", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(PUBLIC_STUDIO_FIXTURE) }));
}

/** One of the studio's artists (`GET /public/artists/rafaela-costa`), with a portfolio, photos from Instagram and flash. */
export const PUBLIC_ARTIST_FIXTURE = {
  artistId: ARTIST_ID,
  name: "Rafaela Costa",
  slug: "rafaela-costa",
  bio: "Fine line and botanicals, mostly small pieces.",
  profileImageUrl: null,
  portfolioImages: Array.from({ length: 6 }, (_, i) => ({
    imageId: `img-${i}`, imageUrl: "/images/home/engraved-plate-480.webp",
    style: i % 2 ? "blackwork" : "fineline", category: i % 3 ? "fresh" : "design",
  })),
  specializations: ["fineline", "blackwork"],
  hourlyRate: 80,
  averageRating: 4.9,
  reviewCount: 8,
  studioName: PUBLIC_STUDIO_FIXTURE.name,
  studioSlug: PUBLIC_STUDIO_FIXTURE.slug,
  studioCity: PUBLIC_STUDIO_FIXTURE.city,
  studioTimezone: PUBLIC_STUDIO_FIXTURE.timezone,
  showBookingCta: true,
  isOwnProfile: false,
  socialLinks: [{ platform: "Instagram", handle: "rafaela.ink", isVerified: true, profileUrl: "https://www.instagram.com/rafaela.ink" }],
  currency: "EUR",
  countryCode: "AL",
} as const;

/** Serves PUBLIC_ARTIST_FIXTURE with its Instagram photos and one flash design. Call after mockPublicStudio. */
export async function mockPublicArtist(page: Page) {
  const json = (value: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(value) });
  await page.route("**/api/v1/public/artists/rafaela-costa", (route) => route.fulfill(json(PUBLIC_ARTIST_FIXTURE)));
  await page.route("**/api/v1/public/artists/rafaela-costa/instagram*", (route) => route.fulfill(json(
    Array.from({ length: 3 }, (_, i) => ({
      id: `ig-${i}`, instagramMediaId: `m-${i}`, mediaUrl: "/images/home/engraved-plate-480.webp", thumbnailUrl: null,
      caption: `Botanical piece ${i + 1}`, mediaType: "IMAGE", postedAt: "2026-12-01T09:00:00Z", isVisible: true,
    })))));
  await page.route("**/api/v1/public/studios/tinta-alma/design-catalog*", (route) => route.fulfill(json([
    { id: "flash-1", title: "Rosemary branch", description: null, price: 90, artistId: ARTIST_ID, artistName: "Rafaela Costa",
      imageUrl: "/images/home/engraved-plate-480.webp", currency: "EUR" },
  ])));
}

export async function loginAs(page: Page, token: string, email: string, landingUrlPattern: RegExp) {
  const { expect } = await import("@playwright/test");
  await mockAuthLogin(page, token);
  await page.goto("/login");
  await page.getByLabel("Email").fill(email);
  await page.getByLabel("Password", { exact: true }).fill("Password123!");
  await page.getByRole("button", { name: "Sign in" }).click();
  await expect(page).toHaveURL(landingUrlPattern, { timeout: 10_000 });
}

/**
 * The client's studio, with the one field the booking forms can't do without: its time zone. Picked times
 * are read on the studio's clock (S01), so with no zone the form refuses to send a booking (it says the
 * zone is loading or unavailable) — which is right in the app and wrong for a test that means to book.
 * Register it after mockApiFallback, whose generic `[]` would otherwise answer /studios/me.
 */
export async function mockStudioZone(page: Page, timeZone = "Europe/Tirane") {
  await page.route("**/api/v1/studios/me", async (route) => {
    await route.fulfill({
      status: 200,
      contentType: "application/json",
      body: JSON.stringify({ id: STUDIO_ID, timezone: timeZone, currency: "EUR", countryCode: "AL" }),
    });
  });
}

// LP3 (2026-12-06): the home page's two data rows. Six studios near Tirana (the row shows from 3) with long names, and
// twelve published photos (the strip shows from 12), served from the page's own plate image so nothing leaves the host.
export const HOME_STUDIOS = Array.from({ length: 6 }, (_, i) => ({
  studioId: `home-studio-${i}`, name: `Black Lotus Tattoo Collective ${i}`, slug: `black-lotus-${i}`,
  city: "Tirana", coverImageUrl: null, distanceKm: 1.5 + i, artistCount: 3, averageRating: 4.6, reviewCount: 12,
}));
export const HOME_PHOTOS = Array.from({ length: 12 }, (_, i) => ({
  imageId: `home-photo-${i}`, imageUrl: "/images/home/engraved-plate-480.webp", style: "blackwork", category: null,
  artistName: `Artist ${i}`, artistSlug: `artist-${i}`, studioName: `Studio ${i}`, studioSlug: `studio-${i}`,
  averageRating: null, reviewCount: 0, imageAverageRating: null, imageReviewCount: 0, distanceKm: null, viewCount: 0,
}));
export async function mockHomeRows(page: Page, studios: number = 6) {
  await page.route("**/api/v1/public/studios/nearby*", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(HOME_STUDIOS.slice(0, studios)) }));
  await page.route("**/api/v1/public/portfolio/feed*", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", headers: { "X-Total-Count": "12" }, body: JSON.stringify(HOME_PHOTOS) }));
}

/** Nothing within the visitor's distance, something everywhere: Discover widens by itself (DISCOVER-FIXES D3). */
export async function mockOnlyFarAway(page: Page) {
  const far = (url: string): boolean => new URL(url).searchParams.get("radiusKm") === "20000";
  await page.route("**/api/v1/public/studios/nearby*", (route) =>
    route.fulfill({ status: 200, contentType: "application/json", body: JSON.stringify(far(route.request().url()) ? HOME_STUDIOS : []) }));
  await page.route("**/api/v1/public/portfolio/feed*", (route) => {
    const photos = far(route.request().url()) ? HOME_PHOTOS : [];
    return route.fulfill({
      status: 200, contentType: "application/json", headers: { "X-Total-Count": String(photos.length) }, body: JSON.stringify(photos),
    });
  });
}

/** Studio Settings is the slowest page to open here: the dev server sends it as some 360 files, which takes 3 to 5
 *  seconds with a few tests running at once. So opening it gets its own limit, and what a test checks keeps the usual one. */
export const SETTINGS_OPEN_MS = 20_000;

/** Opens Studio Settings, at one card's group if asked, and waits until its groups are there. */
export async function openStudioSettings(page: Page, section?: string) {
  const { expect } = await import("@playwright/test");
  await page.goto(section ? `/studios/me?section=${section}` : "/studios/me");
  await expect(page.getByRole("main").getByRole("heading", { level: 2, name: "Business details" })).toBeVisible({ timeout: SETTINGS_OPEN_MS });
}

/** Studio Settings (/studios/me) for an owner: every card's answer that mockApiFallback's `[]` would break. */
export async function mockStudioSettings(page: Page) {
  const json = (body: unknown) => ({ status: 200, contentType: "application/json", body: JSON.stringify(body) });
  await page.route("**/api/v1/studios/me", (route) => route.fulfill(json({
    id: STUDIO_ID, name: "Tinta & Alma", slug: "tinta-alma", city: "Tirana", latitude: 41.3275, longitude: 19.8187,
    showPlatformBranding: true, allowBrandingRemoval: false, isActive: true, slugLockedAt: null,
    timezone: "Europe/Tirane", countryCode: "AL", currency: "ALL",
    trialExpiresAt: new Date(Date.now() + 14 * 86_400_000).toISOString(), createdAt: new Date().toISOString(),
  })));
  // Every day open, so every row carries its time inputs.
  await page.route(`**/api/v1/studios/${STUDIO_ID}/hours`, (route) => route.fulfill(json(
    Array.from({ length: 7 }, (_, dayOfWeek) => ({ dayOfWeek, startTime: "10:00:00", endTime: "19:00:00", isOpen: true })))));
  await page.route("**/api/v1/studios/me/pay-model", (route) => route.fulfill(json({
    arrangement: "Commission", commissionRate: null, flatFeePerSession: null, reviewedAt: null, currency: "ALL",
  })));
  await page.route("**/api/v1/notifications/preferences", (route) => route.fulfill(json({ preferences: [] })));
  await page.route("**/api/v1/studios/me/audit-log*", (route) => route.fulfill(json({ items: [], totalCount: 0, page: 1, pageSize: 10 })));
}
