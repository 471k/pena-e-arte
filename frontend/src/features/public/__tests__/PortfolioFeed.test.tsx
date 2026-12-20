import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter }   from "react-router-dom";
import { Provider }       from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer }    from "msw/node";
import authReducer        from "@/features/auth/authSlice";
import { publicApi }      from "@/features/public/publicApi";
import { savedImagesApi } from "@/features/public/savedImagesApi";
import { PortfolioFeed }  from "@/features/public/components/PortfolioFeed";
import type { PortfolioImageResponse } from "@/features/public/publicApi";

function makeStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [publicApi.reducerPath]:      publicApi.reducer,
      [savedImagesApi.reducerPath]: savedImagesApi.reducer,
    },
    middleware: (gd) => gd().concat(publicApi.middleware, savedImagesApi.middleware),
  });
}

function renderFeed(
  props: Partial<React.ComponentProps<typeof PortfolioFeed>> = {},
  store: ReturnType<typeof makeStore> = makeStore(),
) {
  render(
    <Provider store={store}>
      <MemoryRouter>
        <PortfolioFeed
          view="list" onViewChange={() => {}}
          lat={null} lng={null} radius={50} keyword="" locationSource="default" city="Tirana"
          sort="newest" onSortChange={() => {}} stayNear={false} onStayNear={() => {}} onRadiusChange={() => {}}
          onClearWords={() => {}} onBrowseStudios={() => {}}
          {...props}
        />
      </MemoryRouter>
    </Provider>,
  );
}

const IMAGES: PortfolioImageResponse[] = [
  {
    imageId:            "img-001",
    imageUrl:           "https://example.com/tattoo1.jpg",
    style:              "blackwork",
    category:           "fresh",
    artistName:         "Ana Lima",
    artistSlug:         "ana-lima",
    studioName:         "Black Ink Lisbon",
    studioSlug:         "black-ink-lisbon",
    averageRating:      4.8,
    reviewCount:        22,
    imageAverageRating: 4.5,
    imageReviewCount:   5,
    distanceKm:         null,
    viewCount:          150,
  },
  {
    imageId:            "img-002",
    imageUrl:           "https://example.com/tattoo2.jpg",
    style:              null,
    category:           null,
    artistName:         "João Costa",
    artistSlug:         "joao-costa",
    studioName:         "Dark Arts Porto",
    studioSlug:         "dark-arts-porto",
    averageRating:      null,
    reviewCount:        0,
    imageAverageRating: null,
    imageReviewCount:   0,
    distanceKm:         3.2,
    viewCount:          40,
  },
];

// Three images for prev/next navigation tests
const IMAGES_NAV: PortfolioImageResponse[] = [
  { ...IMAGES[0], imageId: "img-nav-1" },
  { ...IMAGES[1], imageId: "img-nav-2" },
  { ...IMAGES[0], imageId: "img-nav-3" },
];

const server = setupServer(
  http.get("http://localhost/api/v1/public/portfolio/feed", () =>
    HttpResponse.json(IMAGES),
  ),
  // savedImagesApi — skip=true when not logged in, but handler prevents unhandled-request warnings
  http.get("http://localhost/api/v1/saved-images/ids", () =>
    HttpResponse.json([]),
  ),
  // ReviewSection queries triggered when lightbox opens
  http.get("http://localhost/api/v1/public/portfolio/:imageId/reviews", () =>
    HttpResponse.json([]),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "warn" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

describe("PortfolioFeed", () => {
  it("renders artist name in each tile overlay area (accessible via aria-label)", async () => {
    renderFeed();
    expect(await screen.findByLabelText(/Tattoo by Ana Lima/i)).toBeInTheDocument();
    expect(await screen.findByLabelText(/Tattoo by João Costa/i)).toBeInTheDocument();
  });

  it("each tile has role=listitem", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    const items = screen.getAllByRole("listitem");
    expect(items.length).toBeGreaterThanOrEqual(2);
  });

  it("masonry grid has role=list", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(screen.getByRole("list", { name: /portfolio images/i })).toBeInTheDocument();
  });

  it("attribution strip always shows artist name without hover (visible text)", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    // The always-visible attribution strip contains the artist name as plain text
    expect(screen.getByText("Ana Lima")).toBeInTheDocument();
    expect(screen.getByText("Black Ink Lisbon")).toBeInTheDocument();
  });

  it("shows studio-level rating in attribution strip", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    // Attribution strip shows averageRating (4.8) for the studio, not imageReviewCount
    expect(screen.getByText("4.8")).toBeInTheDocument();
  });

  it("shows distance badge when distanceKm is not null", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by João Costa/i);
    expect(screen.getByText(/3\.2/)).toBeInTheDocument();
  });

  it("does NOT show distance badge when distanceKm is null", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    const anaTile = screen.getByLabelText(/Tattoo by Ana Lima/i);
    expect(anaTile.querySelector("span")?.textContent).not.toMatch(/km/);
  });

  it("does NOT show rating row when reviewCount is 0", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by João Costa/i);
    expect(screen.queryByText("(0)")).not.toBeInTheDocument();
  });

  it("an empty feed with no location says so without a place, and has no sign-up link", async () => {
    server.use(http.get("http://localhost/api/v1/public/portfolio/feed", () => HttpResponse.json([])));
    renderFeed();
    const empty = await screen.findByTestId("discover-empty");
    expect(within(empty).getByRole("heading", { level: 2, name: "No work yet" })).toBeInTheDocument();
    expect(within(empty).getAllByRole("button").map((b) => b.textContent)).toEqual(["Browse studios"]);
    expect(document.querySelector('a[href="/register"]')).toBeNull();
  });

  it("a feed that can't be loaded says so, and 'Try again' asks again", async () => {
    let fail = true;
    server.use(http.get("http://localhost/api/v1/public/portfolio/feed", () =>
      fail ? new HttpResponse(null, { status: 500 }) : HttpResponse.json(IMAGES)));
    const user = userEvent.setup();
    renderFeed();
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load tattoo work. Check your connection and try again.");
    fail = false;
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByLabelText(/Tattoo by Ana Lima/i)).toBeInTheDocument();
  });

  it("each tile is a button (opens lightbox, not a direct link)", async () => {
    renderFeed();
    const tile = await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(tile.tagName).toBe("BUTTON");
  });

  it("'Load more' button is hidden when fewer than 24 images returned", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(screen.queryByRole("button", { name: /load more/i })).not.toBeInTheDocument();
  });

  it("'Load more' button appears when 24 or more images returned", async () => {
    const manyImages: PortfolioImageResponse[] = Array.from({ length: 24 }, (_, i) => ({
      ...IMAGES[0],
      imageId:   `img-${i}`,
      imageUrl:   `https://example.com/tattoo${i}.jpg`,
      artistSlug: `artist-${i}`,
    }));
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", () =>
        HttpResponse.json(manyImages),
      ),
    );
    renderFeed();
    expect(await screen.findByRole("button", { name: /load more/i })).toBeInTheDocument();
  });

  it("clicking 'Load more' loads page 2 content", async () => {
    const user = userEvent.setup();
    const page1: PortfolioImageResponse[] = Array.from({ length: 24 }, (_, i) => ({
      ...IMAGES[0],
      imageId:    `p1-img-${i}`,
      imageUrl:   `https://example.com/p1-tattoo${i}.jpg`,
      artistSlug: `p1-artist-${i}`,
      studioName: "Page One Studio",
    }));
    const page2: PortfolioImageResponse[] = [
      {
        ...IMAGES[1],
        imageId:   "p2-img-0",
        imageUrl:   "https://example.com/p2-unique.jpg",
        artistSlug: "p2-artist",
        studioName: "Page Two Studio",
      },
    ];
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        const url = new URL(request.url);
        return HttpResponse.json(url.searchParams.get("page") === "2" ? page2 : page1);
      }),
    );
    renderFeed();
    const loadMore = await screen.findByRole("button", { name: /load more/i });
    await user.click(loadMore);
    expect(await screen.findByLabelText(/Tattoo by João Costa at Page Two Studio/i))
      .toBeInTheDocument();
  });

  // ── Style chips ────────────────────────────────────────────────────────────

  it("the style row is named by its visible label", () => {
    renderFeed();
    expect(screen.getByText("Style")).toBeVisible();
    expect(screen.getByRole("group", { name: "Style" })).toBeInTheDocument();
  });

  it("'All styles' is on by default, and a click moves the pressed state and its check mark", async () => {
    const user = userEvent.setup();
    renderFeed();
    const styleGroup = screen.getByRole("group", { name: "Style" });
    const all = within(styleGroup).getByRole("button", { name: "All styles" });
    const blackwork = within(styleGroup).getByRole("button", { name: "Blackwork" });
    expect(all).toHaveAttribute("aria-pressed", "true");
    expect(blackwork).toHaveAttribute("aria-pressed", "false");
    // Not by colour alone: the one that is on has an icon, the others have none.
    expect(all.querySelector("svg")).not.toBeNull();
    expect(blackwork.querySelector("svg")).toBeNull();

    await user.click(blackwork);
    expect(blackwork).toHaveAttribute("aria-pressed", "true");
    expect(blackwork.querySelector("svg")).not.toBeNull();
    expect(all).toHaveAttribute("aria-pressed", "false");
    expect(all.querySelector("svg")).toBeNull();
  });

  it("clicking a style chip sends the style param in the feed request", async () => {
    const user       = userEvent.setup();
    let capturedUrl  = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed();
    await user.click(screen.getByRole("button", { name: "Realism" }));
    // Wait for the network call to fire (LP3: a style-filtered empty feed names the style)
    await screen.findByText("No Realism work yet");
    expect(capturedUrl).toContain("style=realism");
  });

  // ── Keyword search ─────────────────────────────────────────────────────────

  it("a non-empty keyword sends the search param in the feed request", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed({ keyword: "dragon" });
    await screen.findByText(/no work matching/i);
    expect(capturedUrl).toContain("search=dragon");
  });

  it("with no limit on distance, the location still goes along, so the distances and 'nearest' work (D5)", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed({
      keyword: "dragon", lat: 38.7, lng: -9.1, radius: "anywhere", locationSource: "geo", sort: "nearest",
    });
    await screen.findByText(/no work matching/i);
    const params = new URL(capturedUrl).searchParams;
    expect(params.get("radiusKm")).toBe("20000");
    expect(params.get("lat")).toBe("38.7");
    expect(params.get("sort")).toBe("nearest");
  });

  it("a keyword search respects an explicit city search", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed({
      keyword: "dragon", lat: 38.7, lng: -9.1, locationSource: "search",
    });
    await screen.findByText(/no work matching/i);
    expect(capturedUrl).toContain("search=dragon");
    expect(capturedUrl).toContain("lat=");
    expect(capturedUrl).toContain("lng=");
  });

  it("with no words, the location applies whatever its source", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json(IMAGES);
      }),
    );
    renderFeed({ keyword: "", lat: 38.7, lng: -9.1, locationSource: "geo" });
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(capturedUrl).toContain("lat=");
    expect(capturedUrl).toContain("lng=");
  });

  it("empty-result state with a keyword shows the keyword-specific message", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", () =>
        HttpResponse.json([]),
      ),
    );
    renderFeed({ keyword: "oni" });
    expect(await screen.findByText("No work matching “oni” yet")).toBeInTheDocument();
  });

  // ── Lightbox navigation ────────────────────────────────────────────────────

  it("lightbox shows prev/next buttons when multiple images exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", () =>
        HttpResponse.json(IMAGES_NAV),
      ),
    );
    const user = userEvent.setup();
    renderFeed();
    const tiles = await screen.findAllByRole("button", { name: /view tattoo by/i });
    // Click the middle tile so both prev and next are present
    await user.click(tiles[1]);
    expect(await screen.findByRole("button", { name: /previous image/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /next image/i })).toBeInTheDocument();
  });

  it("lightbox shows position indicator", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", () =>
        HttpResponse.json(IMAGES_NAV),
      ),
    );
    const user = userEvent.setup();
    renderFeed();
    const tiles = await screen.findAllByRole("button", { name: /view tattoo by/i });
    await user.click(tiles[0]);
    expect(await screen.findByLabelText(/image 1 of 3/i)).toBeInTheDocument();
  });

  it("next button navigates to the following image", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", () =>
        HttpResponse.json(IMAGES_NAV),
      ),
    );
    const user = userEvent.setup();
    renderFeed();
    const tiles = await screen.findAllByRole("button", { name: /view tattoo by/i });
    await user.click(tiles[0]);
    await screen.findByRole("dialog");
    const nextBtn = screen.getByRole("button", { name: /next image/i });
    await user.click(nextBtn);
    expect(screen.getByLabelText(/image 2 of 3/i)).toBeInTheDocument();
  });

  // ── PB7: the lightbox follows its image, not a position ────────────────────
  // Three different artists, so the dialog says which tattoo it is showing.
  const A: PortfolioImageResponse = { ...IMAGES[0], imageId: "img-a", artistName: "Ana Lima" };
  const B: PortfolioImageResponse = { ...IMAGES[1], imageId: "img-b", artistName: "João Costa" };
  const C: PortfolioImageResponse = { ...IMAGES[0], imageId: "img-c", artistName: "Mira Oni", artistSlug: "mira-oni" };

  function feedReturns(images: PortfolioImageResponse[]) {
    server.use(http.get("http://localhost/api/v1/public/portfolio/feed", () => HttpResponse.json(images)));
  }

  it("keeps showing the same tattoo when the list under an open lightbox is re-sorted", async () => {
    feedReturns([A, B, C]);
    const store = makeStore();
    const user = userEvent.setup();
    renderFeed({}, store);
    await user.click(await screen.findByRole("button", { name: /view tattoo by Mira Oni/i }));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByLabelText(/image 3 of 3/i)).toBeInTheDocument();

    // The same three images come back in another order (what a refetch after a new rating would do).
    feedReturns([C, A, B]);
    store.dispatch(publicApi.util.invalidateTags(["PortfolioFeed"]));

    expect(await within(dialog).findByLabelText(/image 1 of 3/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("link", { name: "Mira Oni" })).toBeInTheDocument();
  });

  it("closes when its tattoo leaves the list, and does not open again by itself when it comes back", async () => {
    feedReturns([A, B, C]);
    const store = makeStore();
    const user = userEvent.setup();
    renderFeed({}, store);
    await user.click(await screen.findByRole("button", { name: /view tattoo by Mira Oni/i }));
    await screen.findByRole("dialog");

    feedReturns([A, B]);
    store.dispatch(publicApi.util.invalidateTags(["PortfolioFeed"]));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());

    feedReturns([A, B, C]);
    store.dispatch(publicApi.util.invalidateTags(["PortfolioFeed"]));
    await screen.findByRole("button", { name: /view tattoo by Mira Oni/i });
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("lightbox has at least one close button named 'Close'", async () => {
    const user = userEvent.setup();
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    await user.click(screen.getByLabelText(/Tattoo by Ana Lima/i));
    await screen.findByRole("dialog");
    // shadcn DialogContent renders its own close button in addition to ours,
    // so getAllByRole (not getByRole) is required to handle multiple matches.
    expect(screen.getAllByRole("button", { name: /^close$/i }).length).toBeGreaterThanOrEqual(1);
  });

  it("lightbox shows 'Book with artist' link", async () => {
    const user = userEvent.setup();
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    await user.click(screen.getByLabelText(/Tattoo by Ana Lima/i));
    expect(await screen.findByRole("link", { name: /book with ana lima/i })).toBeInTheDocument();
  });

  it("lightbox shows 'View artist profile' link", async () => {
    const user = userEvent.setup();
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    await user.click(screen.getByLabelText(/Tattoo by Ana Lima/i));
    expect(await screen.findByRole("link", { name: /view artist profile/i })).toBeInTheDocument();
  });
});

describe("PortfolioFeed — style chips accessibility", () => {
  it("every filter chip is at least 44px tall, for WCAG 2.5.5 touch target compliance", async () => {
    renderFeed();
    await waitFor(() =>
      expect(screen.queryByLabelText("Loading portfolio")).not.toBeInTheDocument()
    );

    const chips = ["Show", "Style"].flatMap((name) => within(screen.getByRole("group", { name })).getAllByRole("button"));
    expect(chips).toHaveLength(13);
    chips.forEach((chip) => {
      expect(chip.className).toContain("min-h-11");
    });
  });
});

describe("PortfolioFeed — the Show row (categories)", () => {
  it("is named by its visible label and starts on 'All work'", async () => {
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(screen.getByText("Show")).toBeVisible();
    const row = screen.getByRole("group", { name: "Show" });
    expect(within(row).getAllByRole("button").map((b) => b.textContent)).toEqual(["All work", "Fresh", "Healed", "Flash & designs"]);
    expect(within(row).getByRole("button", { name: "All work" })).toHaveAttribute("aria-pressed", "true");
  });

  it("selecting a category tab calls the feed query with the category arg and resets accumulated images", async () => {
    const user      = userEvent.setup();
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed();
    const categoryGroup = screen.getByRole("group", { name: "Show" });
    await user.click(within(categoryGroup).getByRole("button", { name: "Healed" }));
    expect(await screen.findByRole("heading", { level: 2, name: "No healed work yet" })).toBeInTheDocument();
    expect(capturedUrl).toContain("category=healed");
    expect(capturedUrl).toContain("page=1");

    await user.click(within(screen.getByTestId("discover-empty")).getByRole("button", { name: "All work" }));
    await waitFor(() => expect(capturedUrl).not.toContain("category="));
    expect(within(categoryGroup).getByRole("button", { name: "All work" })).toHaveAttribute("aria-pressed", "true");
  });

  it("combining a category tab and a style chip sends both params", async () => {
    const user      = userEvent.setup();
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderFeed();
    const categoryGroup = screen.getByRole("group", { name: "Show" });
    await user.click(within(categoryGroup).getByRole("button", { name: "Fresh" }));
    await user.click(screen.getByRole("button", { name: "Blackwork" }));
    await screen.findByText("No fresh Blackwork work yet");
    expect(capturedUrl).toContain("category=fresh");
    expect(capturedUrl).toContain("style=blackwork");
  });

  it("lightbox shows the category badge when present", async () => {
    const user = userEvent.setup();
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    await user.click(screen.getByLabelText(/Tattoo by Ana Lima/i));
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Fresh")).toBeInTheDocument();
  });
});

// ── LP3 PR-1: a style from Discover's ?style=, and the style-named empty state (F2) ──────────────────────

describe("PortfolioFeed — initial style and style-filtered empty state (LP3)", () => {
  it("starts on a known initialStyle: its chip is checked and the first feed request carries it", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json(IMAGES);
      }),
    );
    renderFeed({ initialStyle: "realism" });

    const group = screen.getByRole("group", { name: "Style" });
    expect(within(group).getByRole("button", { name: "Realism" })).toHaveAttribute("aria-pressed", "true");
    await waitFor(() => expect(new URL(capturedUrl).searchParams.get("style")).toBe("realism"));
  });

  it("ignores an unknown initialStyle: 'All styles' stays on and no style param is sent", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json(IMAGES);
      }),
    );
    renderFeed({ initialStyle: "tribal-not-a-style" });

    const group = screen.getByRole("group", { name: "Style" });
    expect(within(group).getByRole("button", { name: "All styles" })).toHaveAttribute("aria-pressed", "true");
    await waitFor(() => expect(capturedUrl).not.toBe(""));
    expect(new URL(capturedUrl).searchParams.has("style")).toBe(false);
  });

  it("tells onStyleChange about a chip click", async () => {
    const changes: string[] = [];
    const user = userEvent.setup();
    renderFeed({ onStyleChange: (style) => changes.push(style) });

    await user.click(screen.getByRole("button", { name: "Japanese" }));
    expect(changes).toEqual(["japanese"]);
  });

  it("an empty feed with a style on names the style and offers 'Every style', which clears it", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/portfolio/feed", ({ request }) =>
        HttpResponse.json(new URL(request.url).searchParams.get("style") ? [] : IMAGES)),
    );
    const changes: string[] = [];
    const user = userEvent.setup();
    renderFeed({ initialStyle: "blackwork", onStyleChange: (style) => changes.push(style) });

    expect(await screen.findByText("No Blackwork work yet")).toBeInTheDocument();
    const every = screen.getByRole("button", { name: "Every style" });
    expect(every.className).toMatch(/min-h-12/);

    await user.click(every);
    expect(changes).toEqual([""]);
    expect(await screen.findByLabelText(/Tattoo by Ana Lima/i)).toBeInTheDocument();
    expect(within(screen.getByRole("group", { name: "Style" }))
      .getByRole("button", { name: "All styles" })).toHaveAttribute("aria-pressed", "true");
  });
});

// ── A new rating reaches the feed without a reload (7 Dec 2026) ──────────────────────────────────────────────────
// The feed is one infinite query: every loaded page lives in one cache entry, and a saved rating invalidates it, so
// each loaded page is fetched again and the list is swapped in place.
describe("PortfolioFeed — after a new rating", () => {
  const FEED = "http://localhost/api/v1/public/portfolio/feed";
  const REVIEWS = "http://localhost/api/v1/public/portfolio/:imageId/reviews";

  function makeSignedInStore() {
    return configureStore({
      reducer: {
        auth: authReducer,
        [publicApi.reducerPath]:      publicApi.reducer,
        [savedImagesApi.reducerPath]: savedImagesApi.reducer,
      },
      middleware: (gd) => gd().concat(publicApi.middleware, savedImagesApi.middleware),
      preloadedState: {
        auth: {
          user: { id: "u-1", email: "client@example.test", name: "Test Client" },
          token: "fake-jwt-token", refreshToken: null, tenantId: "t-1", role: "client" as const,
          pendingReferralCode: null, impersonation: null,
        },
      },
    });
  }

  const UNRATED: PortfolioImageResponse = {
    ...IMAGES[0], imageId: "img-rate", artistName: "Ana Lima",
    averageRating: 4.0, reviewCount: 2, imageAverageRating: null, imageReviewCount: 0,
  };
  const RATED: PortfolioImageResponse = {
    ...UNRATED, averageRating: 4.3, reviewCount: 3, imageAverageRating: 5, imageReviewCount: 1,
  };

  it("a rating given in the lightbox updates the tile and the open lightbox, and the lightbox stays open", async () => {
    let saved = false;
    const feedPages: string[] = [];
    server.use(
      http.get(FEED, ({ request }) => {
        feedPages.push(new URL(request.url).searchParams.get("page") ?? "");
        return HttpResponse.json([saved ? RATED : UNRATED]);
      }),
      http.get(REVIEWS, () => HttpResponse.json({ reviews: [], averageRating: saved ? 5 : null, reviewCount: saved ? 1 : 0 })),
      http.post(REVIEWS, () => { saved = true; return new HttpResponse(null, { status: 201 }); }),
    );
    const user = userEvent.setup();
    renderFeed({}, makeSignedInStore());

    expect(await screen.findByText("Rating: 4.0 out of 5")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /view tattoo by Ana Lima/i }));
    const dialog = await screen.findByRole("dialog");
    expect(feedPages).toEqual(["1"]);

    await user.click(within(dialog).getByRole("radio", { name: /Rate 5 of 5/ }));
    await user.type(within(dialog).getByLabelText("Write a review"), "Clean lines, healed beautifully.");
    await user.click(within(dialog).getByRole("button", { name: "Post review" }));

    // The tile behind the lightbox shows the artist's new average...
    expect(await screen.findByText("Rating: 4.3 out of 5", {}, { timeout: 3000 })).toBeInTheDocument();
    expect(screen.queryByText("Rating: 4.0 out of 5")).not.toBeInTheDocument();
    // ...the lightbox header shows the tattoo's own rating, which it did not have before...
    expect(within(dialog).getByText("(1)")).toBeInTheDocument();
    // ...and it is still the same open lightbox: nothing closed, nothing was loaded twice.
    expect(screen.getByRole("dialog")).toBe(dialog);
    expect(feedPages).toEqual(["1", "1"]);
    // hidden: the open dialog hides the page behind it from the accessibility tree.
    expect(screen.getAllByRole("listitem", { hidden: true })).toHaveLength(1);
  });

  it("with two pages loaded, both are fetched again in order: page one is not left stale and nothing is doubled", async () => {
    let saved = false;
    const feedPages: string[] = [];
    const page1 = (): PortfolioImageResponse[] => Array.from({ length: 24 }, (_, i) => ({
      ...(i === 0 ? (saved ? RATED : UNRATED) : IMAGES[1]),
      imageId: i === 0 ? "img-rate" : `p1-${i}`,
    }));
    const page2: PortfolioImageResponse[] = [{ ...IMAGES[1], imageId: "p2-0", studioName: "Page Two Studio" }];
    server.use(
      http.get(FEED, ({ request }) => {
        const page = new URL(request.url).searchParams.get("page") ?? "";
        feedPages.push(page);
        return HttpResponse.json(page === "2" ? page2 : page1());
      }),
      http.post(REVIEWS, () => { saved = true; return new HttpResponse(null, { status: 201 }); }),
    );
    const user = userEvent.setup();
    const store = makeSignedInStore();
    renderFeed({}, store);
    await user.click(await screen.findByRole("button", { name: /load more/i }));
    await screen.findByLabelText(/Tattoo by João Costa at Page Two Studio/i);
    expect(screen.getAllByRole("listitem")).toHaveLength(25);
    expect(feedPages).toEqual(["1", "2"]);

    await store.dispatch(publicApi.endpoints.createPortfolioImageReview.initiate(
      { imageId: "img-rate", rating: 5, body: "Clean lines, healed beautifully." },
    ));

    // The rated tattoo is on page ONE while page two was the last one fetched: the old paging would have refetched
    // page two only, appended it a second time, and left this number as it was.
    expect(await screen.findByText("Rating: 4.3 out of 5", {}, { timeout: 3000 })).toBeInTheDocument();
    await waitFor(() => expect(feedPages).toEqual(["1", "2", "1", "2"]));
    expect(screen.getAllByRole("listitem")).toHaveLength(25);
    // "Load more" is gone for the same reason as before the rating: page two was short.
    expect(screen.queryByRole("button", { name: /load more/i })).not.toBeInTheDocument();
  });

  it("a refused rating fetches nothing again", async () => {
    const feedPages: string[] = [];
    server.use(
      http.get(FEED, ({ request }) => {
        feedPages.push(new URL(request.url).searchParams.get("page") ?? "");
        return HttpResponse.json([UNRATED]);
      }),
      http.post(REVIEWS, () => HttpResponse.json({ title: "Already reviewed" }, { status: 409 })),
    );
    const store = makeSignedInStore();
    renderFeed({}, store);
    await screen.findByText("Rating: 4.0 out of 5");

    const result = await store.dispatch(publicApi.endpoints.createPortfolioImageReview.initiate(
      { imageId: "img-rate", rating: 5, body: "Clean lines, healed beautifully." },
    ));
    expect("error" in result).toBe(true);
    // Long enough for a refetch to have started if one had been asked for.
    await new Promise((resolve) => setTimeout(resolve, 150));
    expect(feedPages).toEqual(["1"]);
  });

  it("a tattoo the server returns on two pages is shown once", async () => {
    // What a new upload between two page fetches does: the list shifts by one, so the last tattoo of page one comes
    // back as the first of page two.
    const page1: PortfolioImageResponse[] = Array.from({ length: 24 }, (_, i) => ({ ...IMAGES[1], imageId: `p1-${i}` }));
    const page2: PortfolioImageResponse[] = [page1[23], { ...IMAGES[1], imageId: "p2-new", studioName: "Page Two Studio" }];
    server.use(http.get(FEED, ({ request }) =>
      HttpResponse.json(new URL(request.url).searchParams.get("page") === "2" ? page2 : page1)));
    const user = userEvent.setup();
    renderFeed();
    await user.click(await screen.findByRole("button", { name: /load more/i }));
    await screen.findByLabelText(/Tattoo by João Costa at Page Two Studio/i);
    expect(screen.getAllByRole("listitem")).toHaveLength(25);
  });

  it("a changed filter shows the loading state, not 'nothing found', until its answer arrives", async () => {
    let releaseFiltered: () => void = () => undefined;
    const filteredMayAnswer = new Promise<void>((resolve) => { releaseFiltered = resolve; });
    server.use(http.get(FEED, async ({ request }) => {
      if (new URL(request.url).searchParams.get("style")) {
        await filteredMayAnswer;
        return HttpResponse.json([{ ...IMAGES[0], imageId: "img-filtered", artistName: "Mira Oni" }]);
      }
      return HttpResponse.json(IMAGES);
    }));
    const user = userEvent.setup();
    renderFeed();
    await screen.findAllByRole("listitem");

    await user.click(screen.getByRole("button", { name: "Blackwork" }));
    expect(await screen.findByLabelText("Loading portfolio")).toBeInTheDocument();
    expect(screen.queryByTestId("discover-empty")).not.toBeInTheDocument();
    // The previous filter's tattoos are not shown under the new filter's name either.
    expect(screen.queryByRole("listitem")).not.toBeInTheDocument();

    releaseFiltered();
    expect(await screen.findByRole("button", { name: /view tattoo by Mira Oni/i })).toBeInTheDocument();
  });
});

// INK-FOLLOWUPS F2 (19 Dec 2026): the studio rating on a photo is real text for screen readers. A div with no role
// can't carry aria-label (axe aria-prohibited-attr), so the badge holds a visually hidden line instead.
describe("PortfolioFeed — the rating badge for screen readers (INK-FOLLOWUPS)", () => {
  const RATED: PortfolioImageResponse[] = [{ ...IMAGES[0], imageId: "img-rated", averageRating: 4.5, reviewCount: 3 }];
  const UNRATED: PortfolioImageResponse[] = [{ ...IMAGES[0], imageId: "img-unrated", averageRating: null, reviewCount: 0 }];

  it("a rated photo carries the rating as text, and the badge has no aria-label", async () => {
    server.use(http.get("http://localhost/api/v1/public/portfolio/feed", () => HttpResponse.json(RATED)));
    renderFeed();
    const text = await screen.findByText("Rating: 4.5 out of 5");
    expect(text).toHaveClass("sr-only");
    const card = text.closest('[role="listitem"]') as HTMLElement;
    expect(card).not.toBeNull();
    // The badge itself carries no label, and no element carries the badge's label. (The photo's own StarRating,
    // "Rating: … out of 5 stars", is role="img" and may.)
    expect(text.parentElement).not.toHaveAttribute("aria-label");
    expect(card.querySelector('[aria-label="Rating: 4.5 out of 5"]')).toBeNull();
    // The star and the number stay the visible form, hidden from screen readers so the rating isn't read twice.
    expect(within(card).getByText("★")).toHaveAttribute("aria-hidden", "true");
    expect(within(card).getByText("4.5")).toHaveAttribute("aria-hidden", "true");
  });

  it("a photo with no reviews has no rating text", async () => {
    server.use(http.get("http://localhost/api/v1/public/portfolio/feed", () => HttpResponse.json(UNRATED)));
    renderFeed();
    await screen.findByLabelText(/Tattoo by Ana Lima/i);
    expect(screen.queryByText(/^Rating/)).not.toBeInTheDocument();
  });
});
