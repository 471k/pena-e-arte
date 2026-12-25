import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "../platformApi";
import type { SupportFigures } from "../platform.types";
import { SupportFiguresPage } from "../components/SupportFiguresPage";

const URL_FIGURES = "http://localhost/api/v1/platform/support-figures";
const FIGURES: SupportFigures = {
  days: 7,
  chatsByDay: [{ date: "2026-12-22", chats: 1 }, { date: "2026-12-23", chats: 6 }, { date: "2026-12-24", chats: 3 }],
  chats: 10, chatsWithRequest: 2, answered: 17, noAnswer: 3, helpful: 3, notHelpful: 1, requests: 5, modelCalls: 20, failedCalls: 1,
  costThisMonthUsd: 4.268, costAlertUsd: 15, costCeilingUsd: 30, state: "On",
  unanswered: [{ text: "can i pay in two parts", count: 3 }, { text: "write to [email]", count: 1 }],
};
let figures: SupportFigures = FIGURES;
let asked: (string | null)[] = [];

const server = setupServer(http.get(URL_FIGURES, ({ request }) => {
  asked.push(new URL(request.url).searchParams.get("days"));
  return HttpResponse.json(figures);
}));
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { figures = FIGURES; asked = []; });
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u4", email: "admin@platform.test" }, token: "fake", tenantId: null, role: "admin" } as any,
    },
  });
  render(<Provider store={store}><MemoryRouter><SupportFiguresPage /></MemoryRouter></Provider>);
  return userEvent.setup();
}
/** The card with this label, its number and its small lines. */
const card = async (label: string): Promise<HTMLElement> => (await screen.findByText(label)).parentElement!;

describe("SupportFiguresPage", () => {
  it("shows the chats, the shares and the cost", async () => {
    renderPage();
    expect(await card("Chats")).toHaveTextContent("10");
    expect(await card("Solved without a person")).toHaveTextContent("80%");
    expect(await card("Questions without an answer")).toHaveTextContent("15%");
    expect(await card("Questions without an answer")).toHaveTextContent("3 of 20");
    expect(await card("Thumbs up")).toHaveTextContent("75%");
    expect(await card("Support requests")).toHaveTextContent("5");
    expect(await card("Cost this month")).toHaveTextContent("$4.27");
    expect(await card("Cost this month")).toHaveTextContent("An email goes out at $15.00, and it pauses at $30.00");
    expect(await card("Cost this month")).toHaveTextContent("20 calls to the model in 7 days, 1 failed");
    expect(screen.getByRole("img", { name: "Chats a day in the last 7 days. Most on 23 Dec: 6 chats." })).toBeInTheDocument();
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("lists what people asked most without an answer", async () => {
    renderPage();
    const rows = within(await screen.findByRole("table")).getAllByRole("row").slice(1);
    expect(rows.map((r) => r.textContent)).toEqual(["can i pay in two parts3", "write to [email]1"]);
  });

  it("asks again for another period", async () => {
    const user = renderPage();
    await screen.findByText("Chats");
    await user.click(screen.getByRole("button", { name: "30 days" }));
    await waitFor(() => expect(asked).toEqual(["7", "30"]));
    expect(screen.getByRole("button", { name: "30 days" })).toHaveAttribute("aria-pressed", "true");
  });

  it("with no chats there are dashes, not 0% or NaN", async () => {
    figures = {
      ...FIGURES, chatsByDay: FIGURES.chatsByDay.map((d) => ({ ...d, chats: 0 })), chats: 0, chatsWithRequest: 0, answered: 0, noAnswer: 0,
      helpful: 0, notHelpful: 0, unanswered: [], costThisMonthUsd: 0, state: "Off",
    };
    renderPage();
    expect(await card("Solved without a person")).toHaveTextContent("–");
    expect(document.body).not.toHaveTextContent(/NaN|0%/);
    expect(screen.getByText("No chats in these 7 days.")).toBeInTheDocument();
    expect(screen.getByText(/^nothing\. every question got an answer/i)).toBeInTheDocument();
    expect(screen.getByRole("status")).toHaveTextContent("The assistant is switched off.");
  });

  it("says when the month's limit paused it", async () => {
    figures = { ...FIGURES, costThisMonthUsd: 30.01, state: "Paused" };
    renderPage();
    expect(await screen.findByRole("status")).toHaveTextContent("The assistant reached $30.00 this month and is paused until the month ends.");
  });

  it("offers another try when the figures didn't load", async () => {
    server.use(http.get(URL_FIGURES, () => new HttpResponse(null, { status: 500 }), { once: true }));
    const user = renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("The figures didn't load.");
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await card("Chats")).toHaveTextContent("10");
  });
});
