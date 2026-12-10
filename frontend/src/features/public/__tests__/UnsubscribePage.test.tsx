import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { marketingApi } from "@/features/public/marketingApi";
import { UnsubscribePage } from "@/features/public/components/UnsubscribePage";

const UNSUBSCRIBE_URL = "http://localhost/api/v1/marketing/unsubscribe";
const TOKEN = "0123456789abcdef0123456789abcdef.ab+c/d+e=";

let received: string | null = null;
const server = setupServer(
  http.post(UNSUBSCRIBE_URL, ({ request }) => {
    received = new URL(request.url).searchParams.get("token");
    return HttpResponse.json(null, { status: 200 });
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { cleanup(); received = null; });
afterAll(() => server.close());

function renderAt(entry: string) {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [marketingApi.reducerPath]: marketingApi.reducer },
    middleware: (gd) => gd().concat(marketingApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[entry]}>
        <Routes>
          <Route path="/unsubscribe" element={<UnsubscribePage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe("UnsubscribePage (OPT3)", () => {
  it("sends the token exactly as signed when the link escaped it (emails from OPT3 on)", async () => {
    renderAt(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);

    expect(await screen.findByText("You've been unsubscribed")).toBeInTheDocument();
    expect(received).toBe(TOKEN);
  });

  it("repairs an older link whose unescaped \"+\" reads back as a space", async () => {
    renderAt(`/unsubscribe?token=${TOKEN}`);

    expect(await screen.findByText("You've been unsubscribed")).toBeInTheDocument();
    expect(received).toBe(TOKEN);
  });

  it("says the link is invalid when there is no token, and sends nothing", () => {
    renderAt("/unsubscribe");

    expect(screen.getByText("This unsubscribe link is invalid or has expired")).toBeInTheDocument();
    expect(received).toBeNull();
  });
});
