import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { publicApi, type NearbyStudioResponse } from "@/features/public/publicApi";

// A saved rating changes numbers on Discover: the studio cards (studios/nearby) show the studio's average. These
// pin that each kind of rating marks that list stale, and that a refused rating does not (7 Dec 2026).

const NEARBY = "http://localhost/api/v1/public/studios/nearby";
const ARGS = { lat: 41.3275, lng: 19.8187, radiusKm: 50 };
const STUDIO: NearbyStudioResponse = {
  studioId: "s-1", name: "Tinta Alma", slug: "tinta-alma", city: "Tirana", coverImageUrl: null,
  distanceKm: 1.2, artistCount: 3, averageRating: 4.0, reviewCount: 2,
};

let nearbyRequests = 0;
let saved = false;

const server = setupServer(
  http.get(NEARBY, () => {
    nearbyRequests++;
    return HttpResponse.json([saved ? { ...STUDIO, averageRating: 4.3, reviewCount: 3 } : STUDIO]);
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); nearbyRequests = 0; saved = false; });
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: { [publicApi.reducerPath]: publicApi.reducer },
    middleware: (gd) => gd().concat(publicApi.middleware),
  });
}

type Store = ReturnType<typeof makeStore>;
type Rate = (store: Store) => Promise<unknown>;

const BODY = "Clean lines, healed beautifully.";
const RATINGS: [string, string, Rate][] = [
  ["a studio rating", "http://localhost/api/v1/public/studios/tinta-alma/reviews",
    (store) => store.dispatch(publicApi.endpoints.createStudioReview.initiate(
      { slug: "tinta-alma", appointmentId: "a-1", rating: 5, body: BODY }))],
  ["an artist rating", "http://localhost/api/v1/public/artists/rafaela-costa/reviews",
    (store) => store.dispatch(publicApi.endpoints.createArtistReview.initiate(
      { slug: "rafaela-costa", appointmentId: "a-1", rating: 5, body: BODY }))],
  ["a tattoo rating", "http://localhost/api/v1/public/portfolio/img-1/reviews",
    (store) => store.dispatch(publicApi.endpoints.createPortfolioImageReview.initiate(
      { imageId: "img-1", rating: 5, body: BODY }))],
];

const shownAverage = (store: Store) =>
  publicApi.endpoints.getNearbyStudios.select(ARGS)(store.getState()).data?.[0]?.averageRating;

describe("a new rating and the Discover studio cards", () => {
  it.each(RATINGS)("%s that was saved fetches the studio cards again", async (_label, url, rate) => {
    server.use(http.post(url, () => { saved = true; return new HttpResponse(null, { status: 201 }); }));
    const store = makeStore();
    const subscription = store.dispatch(publicApi.endpoints.getNearbyStudios.initiate(ARGS));
    await subscription;
    expect(shownAverage(store)).toBe(4.0);

    await rate(store);

    await expect.poll(() => shownAverage(store)).toBe(4.3);
    expect(nearbyRequests).toBe(2);
    subscription.unsubscribe();
  });

  it.each(RATINGS)("%s that was refused fetches nothing again", async (_label, url, rate) => {
    server.use(http.post(url, () => HttpResponse.json({ title: "Already reviewed" }, { status: 409 })));
    const store = makeStore();
    const subscription = store.dispatch(publicApi.endpoints.getNearbyStudios.initiate(ARGS));
    await subscription;

    await rate(store);
    // Long enough for a refetch to have started if one had been asked for.
    await new Promise((resolve) => setTimeout(resolve, 150));

    expect(nearbyRequests).toBe(1);
    expect(shownAverage(store)).toBe(4.0);
    subscription.unsubscribe();
  });
});
