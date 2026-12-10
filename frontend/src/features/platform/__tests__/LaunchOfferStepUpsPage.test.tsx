import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { LaunchOfferStepUpsPage, STEP_UP_EMPTY } from "@/features/platform/components/LaunchOfferStepUpsPage";
import type { LaunchOfferStepUpsResponse } from "@/features/platform/platform.types";

// #596 (d): the admin's read-only list of studios in the launch-offer step-up.
const ENDPOINT = "http://localhost/api/v1/platform/launch-offer/step-ups";

const PAGE: LaunchOfferStepUpsResponse = {
  items: [
    {
      id: "su-1", studioId: "s-001aaaaa", studioName: "Ink & Iron", planName: "Solo", interval: "Monthly",
      state: "Notified", noticeSentAt: "2027-01-08T10:00:00Z", earliestMove: "2027-02-08T10:00:00Z", dueAt: null,
      standardAmount: 2000, currency: "ALL", outcome: null,
    },
    {
      id: "su-2", studioId: "s-002bbbbb", studioName: "Black Rose", planName: "Studio", interval: "Yearly",
      state: "FellBack", noticeSentAt: "2027-01-08T10:00:00Z", earliestMove: "2027-02-08T10:00:00Z",
      dueAt: "2027-02-20T10:00:00Z", standardAmount: 220, currency: "EUR", outcome: "RetriesFailed",
    },
  ],
  totalCount: 2,
  page: 1,
  pageSize: 50,
};

const server = setupServer(http.get(ENDPOINT, () => HttpResponse.json(PAGE)));

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      auth:                      authReducer,
      [platformApi.reducerPath]: platformApi.reducer,
    },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
}

function LocationProbe() {
  const location = useLocation();
  return <output data-testid="location">{location.search}</output>;
}

function renderPage(search = "") {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter initialEntries={[`/platform/launch-offer-step-ups${search}`]}>
        <Routes>
          <Route path="/platform/launch-offer-step-ups" element={<><LaunchOfferStepUpsPage /><LocationProbe /></>} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

function captureRequests(): string[] {
  const urls: string[] = [];
  server.use(http.get(ENDPOINT, ({ request }) => {
    urls.push(request.url);
    return HttpResponse.json(PAGE);
  }));
  return urls;
}

describe("LaunchOfferStepUpsPage", () => {
  it("lists each studio with its plan, the notice date, the earliest move and the state", async () => {
    renderPage();

    expect(screen.getByRole("heading", { name: "Offer step-ups" })).toBeInTheDocument();
    const first = (await screen.findByRole("link", { name: "Ink & Iron" })).closest("tr")!;
    expect(within(first).getByText(/Solo \(monthly\)/)).toBeInTheDocument();
    expect(within(first).getByText("8 Jan 2027")).toBeInTheDocument();
    expect(within(first).getByText("8 Feb 2027")).toBeInTheDocument();
    expect(within(first).getByText("Notice sent")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Ink & Iron" })).toHaveAttribute("href", "/platform/studios/s-001aaaaa");

    const second = screen.getByRole("link", { name: "Black Rose" }).closest("tr")!;
    expect(within(second).getByText("Not paid, on Free")).toBeInTheDocument();
    expect(within(second).getByText("RetriesFailed")).toBeInTheDocument();
  });

  it("has no actions: the list is read-only", async () => {
    renderPage();
    await screen.findByRole("link", { name: "Ink & Iron" });
    expect(screen.queryAllByRole("button")).toHaveLength(0);
  });

  it("shows the empty state when no studio is on the step-up", async () => {
    server.use(http.get(ENDPOINT, () => HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 50 })));
    renderPage();
    expect(await screen.findByText(STEP_UP_EMPTY)).toBeInTheDocument();
    expect(STEP_UP_EMPTY).toBe("No studio is on the launch offer step-up yet.");
  });

  it("filters by state through the URL and the request", async () => {
    const urls = captureRequests();
    renderPage();
    await screen.findByRole("link", { name: "Ink & Iron" });

    await userEvent.setup().selectOptions(screen.getByLabelText("State"), "Scheduled");

    await waitFor(() => expect(screen.getByTestId("location")).toHaveTextContent("?state=Scheduled"));
    await waitFor(() => expect(urls.some((u) => new URL(u).searchParams.get("state") === "Scheduled")).toBe(true));
    expect(new URL(urls[0]).searchParams.get("pageSize")).toBe("50");
  });

  it("ignores an unknown state in the URL", async () => {
    const urls = captureRequests();
    renderPage("?state=Bogus");
    await screen.findByRole("link", { name: "Ink & Iron" });
    expect(new URL(urls[0]).searchParams.has("state")).toBe(false);
  });

  it("says so when the list can't be loaded", async () => {
    server.use(http.get(ENDPOINT, () => HttpResponse.json({ message: "boom" }, { status: 500 })));
    renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("Failed to load the step-up list.");
  });
});
