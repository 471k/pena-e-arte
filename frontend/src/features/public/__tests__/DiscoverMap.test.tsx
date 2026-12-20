import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter, useSearchParams } from "react-router-dom";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { publicApi } from "@/features/public/publicApi";
import { savedImagesApi } from "@/features/public/savedImagesApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { DiscoverPage } from "@/features/public/components/DiscoverPage";
import { boundsAround, boundsOf } from "@/features/public/discoverLocation";

// DISCOVER-FIXES Step 6 (D7): List / Map on Discover. Leaflet draws nothing in jsdom, so react-leaflet is mocked the way
// StudioMapPage.test.tsx does it; the real map is checked in a browser (e2e/discover-map.spec.ts).

const { fitBounds, setView } = vi.hoisted(() => ({ fitBounds: vi.fn(), setView: vi.fn() }));
vi.mock("react-leaflet", () => {
  const map = { fitBounds, setView };
  return {
    MapContainer: ({ children }: { children: React.ReactNode }) => <div data-testid="map">{children}</div>,
    TileLayer: () => null,
    Marker: ({ children, title }: { children: React.ReactNode; title: string }) => <div data-testid="pin" data-name={title}>{children}</div>,
    Popup: ({ children }: { children: React.ReactNode }) => <div data-testid="popup">{children}</div>,
    useMap: () => map,
  };
});

const BASE = "http://localhost/api/v1";

/** Every listed studio, as the map's own request returns them. One never had its location set. */
const MAP = [
  { id: "s1", name: "Near One", slug: "near-one", latitude: 41.33, longitude: 19.82, city: "Tirana" },
  { id: "s2", name: "Near Two", slug: "near-two", latitude: 41.31, longitude: 19.45, city: "Durrës" },
  { id: "s3", name: "Far Away", slug: "far-away", latitude: 42.66, longitude: 21.16, city: "Prishtina" },
  { id: "s4", name: "No Place", slug: "no-place", latitude: 0,     longitude: 0,     city: "" },
];

function nearby(index: number) {
  const { id, name, slug, city } = MAP[index];
  return { studioId: id, name, slug, city, coverImageUrl: null, distanceKm: 2, artistCount: 1, averageRating: null, reviewCount: 0 };
}

function work(id: string, index: number) {
  return {
    imageId: id, imageUrl: `https://example.com/${id}.jpg`, style: "blackwork", category: "fresh",
    artistName: "Ana Lima", artistSlug: "ana-lima", studioName: MAP[index].name, studioSlug: MAP[index].slug,
    averageRating: null, reviewCount: 0, imageAverageRating: null, imageReviewCount: 0, distanceKm: 2, viewCount: 1,
  };
}

let mapAsked = 0;
const server = setupServer();

function answers({ studios = [], works = [], map = MAP }: { studios?: unknown[]; works?: unknown[]; map?: unknown[] }): void {
  server.use(
    http.get(`${BASE}/public/studios/nearby`, () => HttpResponse.json(studios)),
    http.get(`${BASE}/public/portfolio/feed`, () => HttpResponse.json(works, { headers: { "X-Total-Count": String(works.length) } })),
    http.get(`${BASE}/studios/map`, () => { mapAsked += 1; return HttpResponse.json(map); }),
  );
}

let search = "";
function Address({ onRender }: { onRender: (address: string) => void }) {
  onRender(useSearchParams()[0].toString());
  return null;
}

function renderAt(path: string): void {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [publicApi.reducerPath]: publicApi.reducer,
      [savedImagesApi.reducerPath]: savedImagesApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(publicApi.middleware, savedImagesApi.middleware, studiosApi.middleware),
  });
  render(<Provider store={store}><MemoryRouter initialEntries={[path]}><DiscoverPage /><Address onRender={(address) => { search = address; }} /></MemoryRouter></Provider>);
}

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { mapAsked = 0; });
afterEach(() => { cleanup(); server.resetHandlers(); vi.clearAllMocks(); });
afterAll(() => server.close());

const names = (): (string | null)[] => screen.queryAllByTestId("pin").map((pin) => pin.getAttribute("data-name"));
/** Beside the tabs; the copy in the result bar (phones) is the second one. CSS shows one of them at a time. */
const viewSwitch = (): HTMLElement => screen.getAllByRole("group", { name: "View" })[0];

describe("Discover — the List / Map switch", () => {
  it("List is on at first and nothing asks for the map; Map writes view=map; List takes it out again", async () => {
    answers({ studios: [nearby(0)] });
    const user = userEvent.setup();
    renderAt("/discover?tab=studios");
    await screen.findByText("Near One");
    expect(within(viewSwitch()).getByRole("button", { name: "List" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.queryByTestId("map")).not.toBeInTheDocument();
    expect(mapAsked).toBe(0);

    await user.click(within(viewSwitch()).getByRole("button", { name: "Map" }));
    expect(search).toBe("tab=studios&view=map");
    expect(within(viewSwitch()).getByRole("button", { name: "Map" })).toHaveAttribute("aria-pressed", "true");
    const region = await screen.findByRole("region", { name: "Map of studios" });
    expect(within(region).getByTestId("map")).toBeInTheDocument();

    await user.click(within(viewSwitch()).getByRole("button", { name: "List" }));
    expect(search).toBe("tab=studios");
    expect(screen.queryByRole("region", { name: "Map of studios" })).not.toBeInTheDocument();
  });
});

describe("Discover — which studios the map shows", () => {
  it("Studios tab: the studios of the list, and the same ones as links under the map", async () => {
    answers({ studios: [nearby(0), nearby(1)] });
    renderAt("/discover?tab=studios&view=map");
    const list = await screen.findByTestId("map-studios");
    expect(names()).toEqual(["Near One", "Near Two"]);
    expect(within(list).getByRole("heading", { level: 2 })).toHaveTextContent("2 studios on the map");
    expect(within(list).getAllByRole("link").map((a) => [a.textContent, a.getAttribute("href")]))
      .toEqual([["Near One Tirana", "/s/near-one"], ["Near Two Durrës", "/s/near-two"]]);
    // The cards are the list's; the map stands in for them.
    expect(screen.queryByText("1 artist")).not.toBeInTheDocument();
  });

  it("Tattoo work tab: the studios behind the photos loaded so far, and a line that says so", async () => {
    answers({ works: [work("a", 0), work("b", 0), work("c", 2)] });
    renderAt("/discover?view=map");
    await screen.findByTestId("map-studios");
    expect(names()).toEqual(["Near One", "Far Away"]);
    expect(screen.getByText("Pins show the studios behind the work in the list.")).toBeInTheDocument();
    expect(screen.queryByLabelText(/View tattoo by/i)).not.toBeInTheDocument();
  });

  it("a pin's popup has the name, the city and both links", async () => {
    answers({ studios: [nearby(1)] });
    renderAt("/discover?tab=studios&view=map");
    const popup = await screen.findByTestId("popup");
    expect(popup).toHaveTextContent("Near Two");
    expect(popup).toHaveTextContent("Durrës");
    expect(within(popup).getByRole("link", { name: "View studio →" })).toHaveAttribute("href", "/s/near-two");
    expect(within(popup).getByRole("link", { name: "Get directions →" }).getAttribute("href")).toContain("41.31%2C19.45");
  });

  it("a studio whose location was never set has no pin", async () => {
    answers({ studios: [nearby(0), nearby(3)] });
    renderAt("/discover?tab=studios&view=map");
    expect(await screen.findByText("1 studio on the map")).toBeInTheDocument();
    expect(names()).toEqual(["Near One"]);
  });
});

describe("Discover — what the map looks at", () => {
  it("a distance: the area around the place, whatever the pins", async () => {
    answers({ studios: [nearby(0)] });
    renderAt("/discover?tab=studios&view=map&km=25");
    await screen.findByTestId("map-studios");
    expect(fitBounds.mock.lastCall?.[0]).toEqual(boundsAround(41.3275, 19.8187, 25));
  });

  it("Anywhere: the pins", async () => {
    answers({ studios: [nearby(0), nearby(2)] });
    renderAt("/discover?tab=studios&view=map&km=anywhere");
    await screen.findByTestId("map-studios");
    await waitFor(() => expect(fitBounds.mock.lastCall?.[0]).toEqual([[41.33, 19.82], [42.66, 21.16]]));
  });

  it("boundsAround is a square of twice the distance, wider in degrees away from the equator", () => {
    const [[south, west], [north, east]] = boundsAround(60, 10, 111.32);
    expect([south, north]).toEqual([59, 61]);
    expect(west).toBeCloseTo(8, 5);
    expect(east).toBeCloseTo(12, 5);
    expect(boundsOf([])).toBeNull();
  });
});

describe("Discover — no pins", () => {
  it("Studios tab: says so, with its buttons, and the map stays", async () => {
    answers({});
    renderAt("/discover?tab=studios&view=map&km=100");
    const empty = await screen.findByTestId("discover-empty");
    expect(within(empty).getByRole("heading", { level: 2 })).toHaveTextContent("No studios to show on the map here yet.");
    expect(within(empty).getByRole("button", { name: "See tattoo work" })).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Map of studios" })).toBeInTheDocument();
    expect(screen.queryByTestId("map-studios")).not.toBeInTheDocument();
  });

  it("Tattoo work tab: a filter that found nothing keeps its own words and buttons", async () => {
    answers({});
    renderAt("/discover?view=map&style=watercolor");
    expect(await screen.findByRole("heading", { level: 2, name: "No Watercolor work in Tirana yet" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Watercolor anywhere" })).toBeInTheDocument();
    expect(await screen.findByRole("region", { name: "Map of studios" })).toBeInTheDocument();
  });

  it("the map's studios couldn't be read: says so, and Try again asks again", async () => {
    answers({ studios: [nearby(0)] });
    server.use(http.get(`${BASE}/studios/map`, () => { mapAsked += 1; return new HttpResponse(null, { status: 500 }); }));
    const user = userEvent.setup();
    renderAt("/discover?tab=studios&view=map");
    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Couldn't load the map's studios.");
    const before = mapAsked;
    answers({ studios: [nearby(0)] });
    await user.click(within(alert).getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("1 studio on the map")).toBeInTheDocument();
    expect(mapAsked).toBe(before + 1);
  });
});
