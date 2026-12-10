import { describe, it, expect, beforeAll, afterAll, afterEach, vi } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Routes, Route, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { publicApi } from "@/features/public/publicApi";
import type { NearbyStudioResponse, PortfolioImageResponse } from "@/features/public/publicApi";
import { HomePage } from "@/features/public/components/HomePage";
import { discoverSearchPath } from "@/features/public/homePage";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import {
  HOME_HEADLINE,
  HOME_SUBLINE,
  HOME_STUDIOS_HEADING,
  HOME_STUDIOS_SENTENCE,
  HOME_STUDIOS_ACTION,
  HOME_SEARCH_SUBMIT,
  HOME_SEARCH_WHAT_LABEL,
  HOME_SEARCH_WHERE_LABEL,
  HOME_STYLES_HEADING,
  HOME_NEARBY_HEADING,
  HOME_NEARBY_SEE_ALL,
  HOME_FIRST_STUDIOS_LINK,
  HOME_LATEST_HEADING,
  HOME_LATEST_SEE_MORE,
  HOME_HOW_HEADING,
  HOME_HOW_STEPS,
  HOME_STUDIOS_BULLETS,
  HOME_STUDIOS_PRICING_ACTION,
  HOME_EYEBROW,
  HOME_PLATE_LABEL,
  HOME_PLATE_SERIES,
  HOME_PLATE_CAPTION,
  HOME_STUDIOS_DISPLAY,
  HOME_STUDIOS_TAGLINE,
} from "@/features/public/homeCopy";

// D3 (10 Dec 2026): the For studios h2 now holds its eyebrow and the display line, separated by a real space.
const STUDIOS_H2: string = `${HOME_STUDIOS_HEADING} ${HOME_STUDIOS_DISPLAY}`;

// The public home page (LP1 clients first, LP3 fuller page, 6 Dec 2026). Signed-in users never reach it
// (IndexRedirect, router.test.tsx). The studios row and the latest-work strip read the public API: loading,
// error and empty (below the thresholds) states are covered below.

const API = "http://localhost/api/v1/public";

function studio(i: number): NearbyStudioResponse {
  return {
    studioId: `s-${i}`, name: `Studio ${i}`, slug: `studio-${i}`, city: "Tirana", coverImageUrl: null,
    distanceKm: i + 0.5, artistCount: 2, averageRating: null, reviewCount: 0,
  };
}
function photo(i: number): PortfolioImageResponse {
  return {
    imageId: `img-${i}`, imageUrl: `https://cdn.example.test/${i}.jpg`, style: "blackwork", category: null,
    artistName: `Artist ${i}`, artistSlug: `artist-${i}`, studioName: `Studio ${i}`, studioSlug: `studio-${i}`,
    averageRating: null, reviewCount: 0, imageAverageRating: null, imageReviewCount: 0, distanceKm: null, viewCount: 0,
  };
}

let studios: NearbyStudioResponse[] = [];
let photos: PortfolioImageResponse[] = [];
const nearbyUrls: string[] = [];
const feedUrls: string[] = [];
const server = setupServer(
  http.get(`${API}/studios/nearby`, ({ request }) => { nearbyUrls.push(request.url); return HttpResponse.json(studios); }),
  http.get(`${API}/portfolio/feed`, ({ request }) => { feedUrls.push(request.url); return HttpResponse.json(photos); }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  studios = [];
  photos = [];
  nearbyUrls.length = 0;
  feedUrls.length = 0;
  vi.restoreAllMocks();
});
afterAll(() => server.close());

function DiscoverProbe() {
  const location = useLocation();
  return <p data-testid="discover-url">{location.pathname + location.search}</p>;
}

function renderHome() {
  const store = configureStore({
    reducer: { auth: authReducer, [publicApi.reducerPath]: publicApi.reducer },
    middleware: (gd) => gd().concat(publicApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/"]}>
        <Routes>
          <Route path="/" element={<HomePage />} />
          <Route path="/discover" element={<DiscoverProbe />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

/** Wait until both public reads have answered and the page has settled. */
async function settled(): Promise<void> {
  await waitFor(() => {
    expect(nearbyUrls).toHaveLength(1);
    expect(feedUrls).toHaveLength(1);
  });
  await waitFor(() => expect(screen.queryByLabelText("Loading studios")).not.toBeInTheDocument());
}

describe("HomePage: hero and search (LP3 S1)", () => {
  it("has exactly one h1, the client headline, and no wordmark", async () => {
    renderHome();
    await settled();
    const h1s = screen.getAllByRole("heading", { level: 1 });
    expect(h1s).toHaveLength(1);
    expect(h1s[0]).toHaveTextContent(HOME_HEADLINE);
    expect(document.querySelector(".font-wordmark")).toBeNull();
    expect(screen.getByText(HOME_SUBLINE)).toBeInTheDocument();
  });

  it("has labelled What and Where fields in a search form", async () => {
    renderHome();
    await settled();
    const form = screen.getByRole("search");
    expect(within(form).getByLabelText(HOME_SEARCH_WHAT_LABEL)).toHaveAttribute("name", "q");
    expect(within(form).getByLabelText(HOME_SEARCH_WHERE_LABEL)).toHaveAttribute("name", "where");
  });

  it("keeps one main action: Discover studios is the only filled control on the page", async () => {
    studios = [1, 2, 3].map(studio);
    renderHome();
    await settled();
    const submit = screen.getByRole("button", { name: HOME_SEARCH_SUBMIT });
    expect(submit).toHaveAttribute("type", "submit");
    expect(submit.className).toMatch(/(^|\s)bg-primary(\s|$)/);
    // wrapLabel's whitespace-normal must replace the base whitespace-nowrap (cn / tailwind-merge), or the label can't
    // wrap at 320px and 200% text: Tailwind emits nowrap after normal, so with both classes nowrap wins.
    expect(submit.className).not.toMatch(/whitespace-nowrap/);
    const filled = Array.from(document.querySelectorAll("main a, main button"))
      .filter((el) => /(^|\s)bg-primary(\s|$)/.test(el.className));
    expect(filled).toEqual([submit]);
  });

  it.each([
    ["both fields", "fineline", "Tirana", "/discover?q=fineline&where=Tirana"],
    ["only the style", "realism", "", "/discover?q=realism"],
    ["only the city", "", "Durrës", "/discover?where=Durr%C3%ABs"],
    ["neither", "", "", "/discover"],
    ["text needing encoding", "black & grey", "Sarandë", "/discover?q=black+%26+grey&where=Sarand%C3%AB"],
  ])("search with %s opens %s", async (_case, what, where, expected) => {
    const user = userEvent.setup();
    renderHome();
    await settled();
    if (what) await user.type(screen.getByLabelText(HOME_SEARCH_WHAT_LABEL), what);
    if (where) await user.type(screen.getByLabelText(HOME_SEARCH_WHERE_LABEL), where);

    await user.click(screen.getByRole("button", { name: HOME_SEARCH_SUBMIT }));

    expect(await screen.findByTestId("discover-url")).toHaveTextContent(expected);
  });

  it("discoverSearchPath trims and drops empty fields; Discover reads the values back decoded", () => {
    expect(discoverSearchPath("  fineline ", "   ")).toBe("/discover?q=fineline");
    const params = new URLSearchParams(discoverSearchPath("black & grey", "Sarandë").split("?")[1]);
    expect(params.get("q")).toBe("black & grey");
    expect(params.get("where")).toBe("Sarandë");
  });

  it("shows the decorative hero plate as a sized, eager WebP set with empty alt", async () => {
    renderHome();
    await settled();
    const plate = document.querySelector('img[src="/images/home/engraved-plate-800.webp"]');
    expect(plate).not.toBeNull();
    expect(plate).toHaveAttribute("alt", "");
    expect(plate).toHaveAttribute("width", "1254");
    expect(plate).toHaveAttribute("height", "1254");
    expect(plate).toHaveAttribute("loading", "eager");
    expect(plate?.getAttribute("srcset")).toMatch(/480w.*800w.*1254w/);
  });

  it("frames the plate as the brand composition does: a hidden label strip, the engraving and a read caption (D3)", async () => {
    renderHome();
    await settled();
    const figure = screen.getByRole("figure");
    expect(within(figure).getByText(HOME_PLATE_CAPTION).tagName).toBe("FIGCAPTION");
    expect(figure.querySelector('img[src="/images/home/engraved-plate-800.webp"]')).not.toBeNull();
    const strip = screen.getByTestId("home-plate-strip");
    expect(strip).toHaveAttribute("aria-hidden", "true");
    expect(strip).toHaveTextContent(HOME_PLATE_LABEL);
    expect(strip).toHaveTextContent(HOME_PLATE_SERIES);
    // The caption names the figure, so the plate is announced once, by its words, not as an unnamed image.
    expect(figure).toHaveAccessibleName(HOME_PLATE_CAPTION);
  });

  it("sets the hero as the composition: eyebrow, display h1 in the brand display face, then the accent rule (D3)", async () => {
    renderHome();
    await settled();
    const h1 = screen.getByRole("heading", { level: 1, name: HOME_HEADLINE });
    expect(h1.className).toContain("font-brand-display");
    const eyebrow = screen.getByText(HOME_EYEBROW);
    expect(eyebrow.compareDocumentPosition(h1) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const rule = screen.getByTestId("home-hero-rule");
    expect(rule).toHaveAttribute("aria-hidden", "true");
    expect(rule.className).toContain("bg-primary");
    expect(h1.compareDocumentPosition(rule) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("never asks the browser for the visitor's location", async () => {
    const getCurrentPosition = vi.fn();
    const watchPosition = vi.fn();
    Object.defineProperty(navigator, "geolocation", { configurable: true, value: { getCurrentPosition, watchPosition } });
    const user = userEvent.setup();
    studios = [1, 2, 3].map(studio);
    renderHome();
    await settled();
    await user.click(screen.getByRole("button", { name: HOME_SEARCH_SUBMIT }));
    expect(getCurrentPosition).not.toHaveBeenCalled();
    expect(watchPosition).not.toHaveBeenCalled();
  });
});

describe("HomePage: browse by style (LP3 S8)", () => {
  it("links the 8 app styles, in order, to Discover's style filter", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: HOME_STYLES_HEADING }).closest("section")!;
    const links = within(section).getAllByRole("link");
    expect(links.map((a) => a.textContent)).toEqual(TATTOO_STYLE_OPTIONS.map((s) => s.label));
    expect(links.map((a) => a.getAttribute("href"))).toEqual(TATTOO_STYLE_OPTIONS.map((s) => `/discover?style=${s.value}`));
    for (const a of links) expect(a.className).toContain("min-h-11");
  });
});

describe("HomePage: studios near Tirana (LP3 S2)", () => {
  it("asks for studios within 100 km of Tirana", async () => {
    renderHome();
    await settled();
    const url = new URL(nearbyUrls[0]);
    expect(url.searchParams.get("lat")).toBe("41.3275");
    expect(url.searchParams.get("lng")).toBe("19.8187");
    expect(url.searchParams.get("radiusKm")).toBe("100");
  });

  it.each([0, 1, 2])("with %i studios shows no row, and the studio line links to /register", async (n) => {
    studios = Array.from({ length: n }, (_, i) => studio(i));
    renderHome();
    await settled();
    expect(screen.queryByRole("heading", { name: HOME_NEARBY_HEADING })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: HOME_FIRST_STUDIOS_LINK })).toHaveAttribute("href", "/register");
  });

  it.each([[3, 3], [8, 6]])("with %i studios shows the row with %i cards and See all studios", async (n, cards) => {
    studios = Array.from({ length: n }, (_, i) => studio(i));
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: HOME_NEARBY_HEADING }).closest("section")!;
    expect(within(section).getAllByRole("listitem")).toHaveLength(cards);
    expect(within(section).getByRole("link", { name: /^Studio 0 / }))
      .toHaveAttribute("href", "/s/studio-0");
    expect(within(section).getByRole("link", { name: HOME_NEARBY_SEE_ALL })).toHaveAttribute("href", "/discover?tab=studios");
    // The studio line appears only in the row's place, never beside it.
    expect(screen.queryByRole("link", { name: HOME_FIRST_STUDIOS_LINK })).not.toBeInTheDocument();
    expect(screen.queryAllByRole("link").filter((a) => a.getAttribute("href") === "/register")).toHaveLength(0);
  });

  it("shows 3 skeleton cards while loading", async () => {
    server.use(http.get(`${API}/studios/nearby`, async () => { await delay("infinite"); return HttpResponse.json([]); }));
    renderHome();
    const skeleton = await screen.findByLabelText("Loading studios");
    expect(skeleton.children).toHaveLength(3);
    expect(screen.getByRole("heading", { level: 2, name: HOME_NEARBY_HEADING })).toBeInTheDocument();
  });

  it("on an error shows the studio line and no error text", async () => {
    server.use(http.get(`${API}/studios/nearby`, () => HttpResponse.json({ title: "boom" }, { status: 500 })));
    renderHome();
    expect(await screen.findByRole("link", { name: HOME_FIRST_STUDIOS_LINK })).toHaveAttribute("href", "/register");
    expect(screen.queryByText(/error|wrong|boom|failed/i)).not.toBeInTheDocument();
  });
});

describe("HomePage: latest work (LP3 S3)", () => {
  it("asks the feed for 12 photos with no location", async () => {
    renderHome();
    await settled();
    const url = new URL(feedUrls[0]);
    expect(url.searchParams.get("pageSize")).toBe("12");
    expect(url.searchParams.get("page")).toBe("1");
    expect(url.searchParams.has("lat")).toBe(false);
  });

  it("with 11 photos shows nothing in its place", async () => {
    photos = Array.from({ length: 11 }, (_, i) => photo(i));
    renderHome();
    await settled();
    expect(screen.queryByRole("heading", { name: HOME_LATEST_HEADING })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: HOME_LATEST_SEE_MORE })).not.toBeInTheDocument();
  });

  it("with 12 photos shows the strip: lazy, sized tiles and See more work", async () => {
    photos = Array.from({ length: 12 }, (_, i) => photo(i));
    renderHome();
    await settled();
    const section = (await screen.findByRole("heading", { level: 2, name: HOME_LATEST_HEADING })).closest("section")!;
    const images = within(section).getAllByRole("img");
    expect(images).toHaveLength(12);
    expect(images[0]).toHaveAttribute("alt", "Tattoo by Artist 0 at Studio 0");
    expect(images[0]).toHaveAttribute("loading", "lazy");
    expect(images[0]).toHaveAttribute("width", "400");
    expect(within(section).getByRole("link", { name: HOME_LATEST_SEE_MORE })).toHaveAttribute("href", "/discover");
  });
});

describe("HomePage: how booking works and the For studios band (LP3 S4, S6)", () => {
  it("lists the 3 booking steps", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: HOME_HOW_HEADING }).closest("section")!;
    expect(within(section).getAllByRole("listitem").map((li) => li.textContent)).toEqual([...HOME_HOW_STEPS]);
  });

  it("has a For studios band: h2, sentence, 3 bullets, See how it works, See pricing and the nav", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: STUDIOS_H2 }).closest("section")!;
    expect(within(section).getByText(HOME_STUDIOS_SENTENCE)).toBeInTheDocument();
    expect(within(section).getAllByRole("listitem").map((li) => li.textContent)).toEqual([...HOME_STUDIOS_BULLETS]);
    expect(within(section).getByRole("link", { name: HOME_STUDIOS_ACTION })).toHaveAttribute("href", "/features");
    const pricing = within(section).getByRole("link", { name: HOME_STUDIOS_PRICING_ACTION });
    expect(pricing).toHaveAttribute("href", "/pricing");
    expect(pricing.className).not.toMatch(/(^|\s)bg-primary(\s|$)/);
    const nav = within(section).getByRole("navigation", { name: "For studios" });
    expect(within(nav).getByRole("link", { name: "Features" })).toHaveAttribute("href", "/features");
    expect(within(nav).getByRole("link", { name: "Pricing" })).toHaveAttribute("href", "/pricing");
    expect(within(nav).getByRole("link", { name: "FAQ" })).toHaveAttribute("href", "/faq");
  });

  it("carries the composition's studio-facing words in the band: eyebrow first, display line, rule, tagline (D3)", async () => {
    renderHome();
    await settled();
    const h2 = screen.getByRole("heading", { level: 2, name: STUDIOS_H2 });
    expect(within(h2).getByText(HOME_STUDIOS_DISPLAY).className).toContain("font-brand-display");
    const section = h2.closest("section")!;
    expect(within(section).getByTestId("home-studios-rule")).toHaveAttribute("aria-hidden", "true");
    expect(within(section).getByText(HOME_STUDIOS_TAGLINE)).toBeInTheDocument();
  });

  it("orders its sections h1, then one h2 each, in the spec's order", async () => {
    studios = [1, 2, 3].map(studio);
    photos = Array.from({ length: 12 }, (_, i) => photo(i));
    renderHome();
    await settled();
    await screen.findByRole("heading", { name: HOME_LATEST_HEADING });
    const headings = Array.from(document.querySelectorAll("main h1, main h2")).map((h) => `${h.tagName}:${h.textContent}`);
    expect(headings).toEqual([
      `H1:${HOME_HEADLINE}`, `H2:${HOME_STYLES_HEADING}`, `H2:${HOME_NEARBY_HEADING}`,
      `H2:${HOME_LATEST_HEADING}`, `H2:${HOME_HOW_HEADING}`, `H2:${STUDIOS_H2}`,
    ]);
  });

  it("uses no raw violet classes", async () => {
    studios = [1, 2, 3].map(studio);
    photos = Array.from({ length: 12 }, (_, i) => photo(i));
    const { container } = renderHome();
    await settled();
    await screen.findByRole("heading", { name: HOME_LATEST_HEADING });
    for (const el of Array.from(container.querySelectorAll("main *"))) {
      expect(el.getAttribute("class") ?? "").not.toMatch(/violet-/);
    }
  });
});
