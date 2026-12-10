import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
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
const QUESTION = "Stop marketing emails from this studio?";
const CONFIRM = { name: "Confirm unsubscribe" } as const;
const INVALID = "This unsubscribe link is invalid or has expired";

let received: string[] = [];
let answer: () => Response = () => HttpResponse.json(null, { status: 200 });
const server = setupServer(
  http.post(UNSUBSCRIBE_URL, ({ request }) => {
    received.push(new URL(request.url).searchParams.get("token") ?? "");
    return answer();
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  cleanup();
  received = [];
  answer = () => HttpResponse.json(null, { status: 200 });
});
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

/** Lets any request the page might send on its own go out and be answered before the test looks. */
async function settle() {
  await new Promise((resolve) => setTimeout(resolve, 50));
}

describe("UnsubscribePage (UNSUB1): asks before it acts", () => {
  it("sends nothing on load: it asks, says booking emails aren't affected, and offers the confirm button", async () => {
    renderAt(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);
    await settle();

    expect(screen.getByRole("heading", { name: QUESTION })).toBeInTheDocument();
    expect(screen.getByText("Booking emails, like confirmations and reminders, aren't affected.")).toBeInTheDocument();
    expect(screen.getByRole("button", CONFIRM)).toBeEnabled();
    expect(screen.queryByText("You've been unsubscribed")).not.toBeInTheDocument();
    expect(received).toEqual([]);
  });

  it("sends exactly one request on the click, then shows the success state", async () => {
    const user = userEvent.setup();
    renderAt(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);

    await user.click(screen.getByRole("button", CONFIRM));

    expect(await screen.findByText("You've been unsubscribed")).toBeInTheDocument();
    expect(screen.getByText("You won't receive marketing emails from this studio anymore.")).toBeInTheDocument();
    expect(screen.queryByRole("button", CONFIRM)).not.toBeInTheDocument();
    await settle();
    expect(received).toEqual([TOKEN]);
  });

  it("an invalid or expired token shows the error only after the click", async () => {
    const user = userEvent.setup();
    answer = () => HttpResponse.json({ status: 400, message: "Invalid or expired unsubscribe link." }, { status: 400 });
    renderAt(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);
    await settle();
    expect(screen.queryByText(INVALID)).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", CONFIRM));

    expect(await screen.findByText(INVALID)).toBeInTheDocument();
    expect(screen.queryByRole("button", CONFIRM)).not.toBeInTheDocument();
    expect(received).toEqual([TOKEN]);
  });

  it("says the link is invalid when there is no token, offers no button and sends nothing", async () => {
    renderAt("/unsubscribe");
    await settle();

    expect(screen.getByText(INVALID)).toBeInTheDocument();
    expect(screen.queryByRole("button", CONFIRM)).not.toBeInTheDocument();
    expect(received).toEqual([]);
  });
});

describe("UnsubscribePage (OPT3): the token is sent exactly as signed", () => {
  it("sends the token exactly as signed when the link escaped it (emails from OPT3 on)", async () => {
    const user = userEvent.setup();
    renderAt(`/unsubscribe?token=${encodeURIComponent(TOKEN)}`);

    await user.click(screen.getByRole("button", CONFIRM));

    expect(await screen.findByText("You've been unsubscribed")).toBeInTheDocument();
    expect(received).toEqual([TOKEN]);
  });

  it("repairs an older link whose unescaped \"+\" reads back as a space", async () => {
    const user = userEvent.setup();
    renderAt(`/unsubscribe?token=${TOKEN}`);

    await user.click(screen.getByRole("button", CONFIRM));

    expect(await screen.findByText("You've been unsubscribed")).toBeInTheDocument();
    expect(received).toEqual([TOKEN]);
  });
});
