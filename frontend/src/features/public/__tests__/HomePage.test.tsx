import { describe, it, expect, beforeAll, afterAll, afterEach, vi } from "vitest";
import { render, screen, cleanup, within, waitFor, fireEvent } from "@testing-library/react";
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
  HOME_STYLES_HEADING,
  HOME_NEARBY_HEADING,
  HOME_NEARBY_SEE_ALL,
  HOME_FIRST_STUDIOS_LINK,
  HOME_LATEST_HEADING,
  HOME_LATEST_SEE_MORE,
  HOME_HOW_HEADING,
  HOME_HOW_STEP_TITLES,
  HOME_HOW_STEP_LINES,
  HOME_STUDIOS_BULLETS,
  HOME_STUDIOS_PRICING_ACTION,
  HOME_STUDIOS_REGISTER_ACTION,
  HOME_STUDIOS_FAQ_ACTION,
  HOME_STYLES_ALL,
  HOME_EYEBROW,
  HOME_PLATE_CAPTION,
  HOME_STUDIOS_DISPLAY,
  HOME_STUDIOS_TAGLINE,
} from "@/features/public/homeCopy";
import { SEARCH_FIELD_HINT, SEARCH_FIELD_LABEL } from "@/features/public/search/searchCopy";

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
const suggestionUrls: string[] = [];
const server = setupServer(
  http.get(`${API}/search/suggestions`, ({ request }) => {
    suggestionUrls.push(request.url);
    return HttpResponse.json({ artists: [] });
  }),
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
  suggestionUrls.length = 0;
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

  it("has one search field (REDESIGN-INK P2): a labelled combobox described by its hint, in the search form", async () => {
    renderHome();
    await settled();
    const form = screen.getByRole("search");
    const field = within(form).getByRole("combobox", { name: SEARCH_FIELD_LABEL });
    expect(field).toHaveAccessibleDescription(SEARCH_FIELD_HINT);
    expect(field).toHaveAttribute("placeholder", "e.g. fineline in Tirana");
    expect(within(form).queryAllByRole("textbox")).toHaveLength(0);
    expect(within(form).getAllByRole("combobox")).toHaveLength(1);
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
    ["a style and a city", "blackwork near Durrës", "/discover?style=blackwork&where=Durr%C3%ABs"],
    ["a style and words", "Japanese sleeve artist", "/discover?style=japanese&q=sleeve"],
    ["Albanian words", "japonez në Elbasan", "/discover?style=japanese&where=Elbasan"],
    ["only a style", "realism", "/discover?style=realism"],
    ["only a city", "Durres", "/discover?where=Durr%C3%ABs"],
    ["a name", "Ana Hoxha", "/discover?q=Ana+Hoxha"],
    ["nothing", "", "/discover"],
    ["text needing encoding", "black & grey in Sarandë", "/discover?q=black+%26+grey&where=Sarand%C3%AB"],
  ])("a search with %s opens %s", async (_case, text, expected) => {
    const user = userEvent.setup();
    renderHome();
    await settled();
    if (text) await user.type(screen.getByRole("combobox", { name: SEARCH_FIELD_LABEL }), text);

    await user.click(screen.getByRole("button", { name: HOME_SEARCH_SUBMIT }));

    expect(await screen.findByTestId("discover-url")).toHaveTextContent(expected);
  });

  it("reads back what it understood as chips, and a chip's button takes its part out of the text", async () => {
    const user = userEvent.setup();
    renderHome();
    await settled();
    const field = screen.getByRole("combobox", { name: SEARCH_FIELD_LABEL });
    expect(screen.queryByText("Understood as")).not.toBeInTheDocument();

    await user.type(field, "blackwork sleeve near Durrës");
    const chips = screen.getByRole("list", { name: "Understood as" });
    expect(within(chips).getAllByRole("button").map((b) => b.getAttribute("aria-label")))
      .toEqual(["Remove style: Blackwork", "Remove city: Durrës", "Remove words: sleeve"]);

    await user.click(within(chips).getByRole("button", { name: "Remove city: Durrës" }));
    expect(field).toHaveValue("Blackwork sleeve");
    expect(field).toHaveFocus();
    await user.click(screen.getByRole("button", { name: "Remove words: sleeve" }));
    expect(field).toHaveValue("Blackwork");
    await user.click(screen.getByRole("button", { name: HOME_SEARCH_SUBMIT }));
    expect(await screen.findByTestId("discover-url")).toHaveTextContent("/discover?style=blackwork");
  });

  it("with the list open, pressing Discover studios keeps focus in the field and the list where it is, then searches (RELAND R4)", async () => {
    const user = userEvent.setup();
    renderHome();
    await settled();
    const field = screen.getByRole("combobox", { name: SEARCH_FIELD_LABEL });
    await user.type(field, "blackwork near Durrës");
    const list = await screen.findByRole("listbox");
    expect(list).toBeVisible();
    // The list is in the flow before the button (it pushes it down), never over it.
    const submit = screen.getByRole("button", { name: HOME_SEARCH_SUBMIT });
    expect(list.compareDocumentPosition(submit) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(list.className).not.toMatch(/\babsolute\b/);

    // Mouse-down's default (moving focus to the button) is prevented, so the field keeps focus and the list stays open.
    expect(fireEvent.mouseDown(submit)).toBe(false);
    expect(document.activeElement).toBe(field);
    expect(screen.getByRole("listbox")).toBeVisible();

    await user.click(submit);
    expect(await screen.findByTestId("discover-url")).toHaveTextContent("/discover?style=blackwork&where=Durr%C3%ABs");
  });

  it("discoverSearchPath trims and drops empty parts, puts the style first; Discover reads the values back decoded", () => {
    expect(discoverSearchPath("  fineline ", "   ")).toBe("/discover?q=fineline");
    expect(discoverSearchPath("", "Durrës", "blackwork")).toBe("/discover?style=blackwork&where=Durr%C3%ABs");
    const params = new URLSearchParams(discoverSearchPath("black & grey", "Sarandë").split("?")[1]);
    expect(params.get("q")).toBe("black & grey");
    expect(params.get("where")).toBe("Sarandë");
  });

  it("renders inside the ink scope (REDESIGN-INK D1), with the header logo on its on-dark files", async () => {
    const { container } = renderHome();
    await settled();
    const scope = container.querySelector('[data-theme="public-ink"]');
    expect(scope).not.toBeNull();
    expect(container.querySelector('[data-theme="public"]')).toBeNull();
    const logos = Array.from(scope!.querySelectorAll('header img[src*="/brand/after-hours/"]')).map((i) => i.getAttribute("src"));
    expect(logos.length).toBeGreaterThan(0);
    // D2: dark in both schemes, so the "auto" logo's prefers-color-scheme <source> must not be there either.
    for (const src of logos) expect(src).toMatch(/-on-dark\.svg$/);
    expect(scope!.querySelector('header source[media*="prefers-color-scheme"]')).toBeNull();
    expect(scope!.querySelector('header img[src$="-on-light.svg"]')).toBeNull();
  });

  it("shows the cartridge as a sized, eager, decorative WebP set whose needle rests on the search line", async () => {
    renderHome();
    await settled();
    const art = screen.getByTestId("home-cartridge");
    expect(art).toHaveAttribute("aria-hidden", "true");
    expect(art.className).toContain("ink-cartridge");
    const img = art.querySelector("img")!;
    expect(img.getAttribute("src")).toBe("/images/home/cartridge-cutout-1254.webp");
    expect(img).toHaveAttribute("alt", "");
    expect(img).toHaveAttribute("width", "1254");
    expect(img).toHaveAttribute("loading", "eager");
    expect(img.getAttribute("srcset")).toMatch(/cartridge-cutout-800\.webp 800w.*cartridge-cutout-1254\.webp 1254w/);
    // Hangs from the fields' wrapper, right after the search line, inside the search form.
    const line = screen.getByTestId("home-search-line");
    expect(line.nextElementSibling).toBe(art);
    // P2: the line and the art close the field's ink-fields wrapper, so its bottom edge is still the line.
    expect(art.parentElement!.classList.contains("ink-fields")).toBe(true);
    expect(art.nextElementSibling).toBeNull();
    expect(line.className).toContain("bg-foreground");
    expect(art.closest("form")).toBe(screen.getByRole("search"));
    // The retired framed plate is gone (D4).
    expect(document.querySelector('img[src*="engraved-plate"]')).toBeNull();
    expect(screen.queryByRole("figure")).not.toBeInTheDocument();
  });

  it("sets the hero: eyebrow, then the h1 in the brand display face, and the caption beside the art (D4)", async () => {
    renderHome();
    await settled();
    const h1 = screen.getByRole("heading", { level: 1, name: HOME_HEADLINE });
    expect(h1.className).toContain("font-brand-display");
    expect(h1.className).toContain("text-balance");
    const eyebrow = screen.getByText(HOME_EYEBROW);
    expect(eyebrow.compareDocumentPosition(h1) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    const caption = screen.getByText(HOME_PLATE_CAPTION);
    expect(caption.className).toContain("font-brand-display");
    // Shown from 900px only (index.css .ink-hero-caption).
    expect(caption.className).toContain("ink-hero-caption");
    expect(screen.queryByText("01 / Studio tools")).not.toBeInTheDocument();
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

describe("HomePage: browse by style (LP3 S8, REDESIGN-INK tiles)", () => {
  it("links the 8 app styles, in order, to Discover's style filter, each a drawn tile", async () => {
    renderHome();
    await settled();
    const tiles = screen.getByTestId("home-style-tiles");
    const links = within(tiles).getAllByRole("link");
    expect(links.map((a) => a.textContent)).toEqual(TATTOO_STYLE_OPTIONS.map((s) => s.label));
    expect(links.map((a) => a.getAttribute("href"))).toEqual(TATTOO_STYLE_OPTIONS.map((s) => `/discover?style=${s.value}`));
    for (const [i, a] of links.entries()) {
      expect(a.className).toContain("min-h-11");
      expect(a.className).toContain("ink-flash-tile");
      const img = a.querySelector("img")!;
      expect(img.getAttribute("src")).toBe(`/images/home/flash/${TATTOO_STYLE_OPTIONS[i].value}-900.webp`);
      expect(img.getAttribute("srcset")).toContain(`/images/home/flash/${TATTOO_STYLE_OPTIONS[i].value}-480.webp 480w`);
      // Decorative: the link's name is the style alone.
      expect(img).toHaveAttribute("alt", "");
      expect(a).toHaveAccessibleName(TATTOO_STYLE_OPTIONS[i].label);
    }
  });

  it("sits on paper, with an All styles link to Discover and 4 columns from 900px", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: HOME_STYLES_HEADING }).closest("section")!;
    expect(section.className).toContain("bg-paper");
    expect(within(section).getByRole("link", { name: HOME_STYLES_ALL })).toHaveAttribute("href", "/discover");
    expect(screen.getByTestId("home-style-tiles").className).toMatch(/grid-cols-2.*min-\[900px\]:grid-cols-4/);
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
    // D6 (REDESIGN-INK): the For studios band's main button goes to /register too; nothing else does.
    const band = screen.getByRole("heading", { level: 2, name: STUDIOS_H2 }).closest("section")!;
    expect(screen.queryAllByRole("link").filter((a) => a.getAttribute("href") === "/register" && !band.contains(a))).toHaveLength(0);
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
  it("lists the 3 booking steps: a numbered h3, its line and its decorative drawing", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: HOME_HOW_HEADING }).closest("section")!;
    const items = within(section).getAllByRole("listitem");
    expect(items).toHaveLength(3);
    expect(within(section).getAllByRole("heading", { level: 3 }).map((h) => h.textContent))
      .toEqual(HOME_HOW_STEP_TITLES.map((t, i) => `${i + 1}. ${t}`));
    for (const [i, li] of items.entries()) {
      expect(within(li).getByText(HOME_HOW_STEP_LINES[i])).toBeInTheDocument();
      const img = li.querySelector("img")!;
      expect(img).toHaveAttribute("alt", "");
      expect(img.getAttribute("src")).toBe(`/images/home/how/${["stencil", "line", "shade"][i]}-1280.webp`);
      // At most 220px wide below 900px.
      expect(img.className).toContain("max-w-[220px]");
    }
  });

  it("keeps LP3's meaning in the split steps; the studio replies, it may decline (Marketing R1)", () => {
    expect(HOME_HOW_STEP_TITLES).toEqual(["Find a studio", "Send a booking request", "The studio replies within 24 hours"]);
    expect(HOME_HOW_STEP_LINES).toEqual([
      "Browse portfolios and styles near you.",
      "Choose an artist and a time, and describe your idea.",
      "If it takes deposits, you can pay yours as soon as you send the request.",
    ]);
  });

  it("has a For studios band with one main button, Start your free trial, then the three links (D6, Marketing R2)", async () => {
    renderHome();
    await settled();
    const section = screen.getByRole("heading", { level: 2, name: STUDIOS_H2 }).closest("section")!;
    expect(section.className).toContain("bg-(--ink-band)");
    expect(within(section).getByText(HOME_STUDIOS_SENTENCE)).toBeInTheDocument();
    expect(within(section).getAllByRole("listitem").map((li) => li.textContent)).toEqual([...HOME_STUDIOS_BULLETS]);
    const links = within(section).getAllByRole("link");
    expect(links.map((a) => [a.textContent, a.getAttribute("href")])).toEqual([
      [HOME_STUDIOS_REGISTER_ACTION, "/register"],
      [HOME_STUDIOS_ACTION, "/features"],
      [HOME_STUDIOS_PRICING_ACTION, "/pricing"],
      [HOME_STUDIOS_FAQ_ACTION, "/faq"],
    ]);
    // One main button: the register link is the only filled control in the band, on the ink ground.
    const register = within(section).getByTestId("home-studios-register");
    expect(register).toHaveTextContent(/^Start your free trial$/);
    expect(register.className).toMatch(/(^|\s)bg-background(\s|$)/);
    expect(register.className).toContain("min-h-[60px]");
    for (const a of links.slice(1)) {
      expect(a.className).not.toMatch(/(^|\s)bg-/);
      expect(a.className).toContain("underline");
      expect(a.className).toContain("min-h-11");
    }
    // White focus ring inside the band.
    for (const a of links) expect(a.className).toContain("focus-visible:ring-primary-foreground");
    // The separate "Features · Pricing · FAQ" nav is gone.
    expect(within(section).queryByRole("navigation")).not.toBeInTheDocument();
    expect(screen.queryByRole("navigation", { name: "For studios" })).not.toBeInTheDocument();
  });

  it("carries the composition's studio-facing words in the band: eyebrow first, display line, tagline (D4)", async () => {
    renderHome();
    await settled();
    const h2 = screen.getByRole("heading", { level: 2, name: STUDIOS_H2 });
    expect(within(h2).getByText(HOME_STUDIOS_DISPLAY).className).toContain("font-brand-display");
    const section = h2.closest("section")!;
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
    // Every section is named by its heading.
    for (const section of Array.from(document.querySelectorAll("main section"))) {
      const id = section.getAttribute("aria-labelledby");
      expect(id, section.className).toBeTruthy();
      expect(document.getElementById(id!)).not.toBeNull();
    }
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
