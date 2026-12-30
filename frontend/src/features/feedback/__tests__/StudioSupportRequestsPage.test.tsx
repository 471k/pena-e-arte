import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { MemoryRouter, useLocation } from "react-router-dom";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { feedbackApi } from "../feedbackApi";
import type { StudioSupportRequest } from "../feedback.types";
import { formatDay } from "../requestLabels";
import { StudioSupportRequestsPage } from "../components/StudioSupportRequestsPage";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const LIST = "http://localhost/api/v1/support/studio-requests";
const FROM_CLIENT: StudioSupportRequest = {
  id: "1a2b3c4d-0000-0000-0000-000000000000", type: "SupportRequest", title: "My booking disappeared", body: "It was there yesterday.",
  status: "Open", studioName: "Ink Soul", submitterRole: "client", submitterName: "Test Client", clientId: "c1", category: "Studio",
  createdAt: "2026-12-20T10:00:00Z", resolvedAt: null, chatReadAt: [],
};
const CHAT_READ_AT = "2026-12-22T09:00:00Z";
const FROM_ARTIST: StudioSupportRequest = {
  ...FROM_CLIENT, id: "9f8e7d6c-0000-0000-0000-000000000000", title: "Holiday in January", body: "Can I block a week?", status: "Resolved",
  submitterRole: "artist", submitterName: null, clientId: null, category: "Other", chatReadAt: [CHAT_READ_AT],
};

let asked: string[] = [];
let page = { items: [FROM_CLIENT, FROM_ARTIST], totalCount: 2 };
const server = setupServer(
  http.get(LIST, ({ request }) => {
    const url = new URL(request.url);
    asked.push(url.search);
    return HttpResponse.json({ ...page, page: Number(url.searchParams.get("page")), pageSize: 20 });
  }),
  http.get("http://localhost/api/v1/feedback/:id/messages", () => HttpResponse.json([])),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { asked = []; page = { items: [FROM_CLIENT, FROM_ARTIST], totalCount: 2 }; });
afterEach(() => { server.resetHandlers(); vi.clearAllMocks(); });
afterAll(() => server.close());

function Address() {
  return <output data-testid="address">{useLocation().search}</output>;
}

function renderPage({ path = "/support-requests", impersonation = null }: { path?: string; impersonation?: object | null } = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, [feedbackApi.reducerPath]: feedbackApi.reducer },
    middleware: (gd) => gd().concat(feedbackApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "o1", email: "owner@test.com" }, token: "fake", tenantId: "t1", role: "owner", impersonation } as any,
    },
  });
  render(<Provider store={store}><MemoryRouter initialEntries={[path]}><StudioSupportRequestsPage /><Address /></MemoryRouter></Provider>);
  return userEvent.setup();
}
const open = async (user: ReturnType<typeof userEvent.setup>, name: RegExp) => {
  const toggle = await screen.findByRole("button", { name, expanded: false });
  await user.click(toggle);
  return within(toggle.parentElement!);
};

describe("StudioSupportRequestsPage", () => {
  it("lists who wrote what, and opens the conversation with the sender's profile", async () => {
    const user = renderPage();
    // The day it was sent, in the reader's own zone (the rule in formatInStudioTimezone.ts).
    const sent = formatDay(FROM_CLIENT.createdAt);
    expect(await screen.findByText(`Test Client (client) · A booking or the studio · ${sent} · SR-1A2B3C4D`)).toBeInTheDocument();
    expect(screen.getByText(/^Someone who is no longer in your studio \(artist\)/)).toBeInTheDocument();

    const card = await open(user, /my booking disappeared/i);
    expect(card.getByText("It was there yesterday.")).toBeInTheDocument();
    expect(card.getByRole("link", { name: "Open Test Client's profile" })).toHaveAttribute("href", "/clients/c1");
  });

  it("the owner can only mark it as reviewing or resolved", async () => {
    const sent: unknown[] = [];
    server.use(http.patch(`${LIST}/${FROM_CLIENT.id}/status`, async ({ request }) => {
      sent.push(await request.json());
      return new HttpResponse(null, { status: 204 });
    }));
    const user = renderPage();
    const card = await open(user, /my booking disappeared/i);
    expect(card.queryByRole("button", { name: /dismissed|^open$/i })).not.toBeInTheDocument();

    page = { items: [{ ...FROM_CLIENT, status: "Reviewing" }], totalCount: 1 };
    await user.click(card.getByRole("button", { name: "Reviewing" }));
    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Marked as reviewing."));
    expect(sent).toEqual([{ status: "Reviewing" }]);
    await waitFor(() => expect(card.getByRole("button", { name: "Reviewing" })).toBeDisabled());
  });

  it("says so when a status didn't go through", async () => {
    server.use(http.patch(`${LIST}/${FROM_CLIENT.id}/status`, () => new HttpResponse(null, { status: 500 })));
    const user = renderPage();
    const card = await open(user, /my booking disappeared/i);
    await user.click(card.getByRole("button", { name: "Resolved" }));
    await waitFor(() => expect(toast.error).toHaveBeenCalledOnce());
    // The message comes before the render that unlocks the button.
    await waitFor(() => expect(card.getByRole("button", { name: "Resolved" })).toBeEnabled());
  });

  it("shows the day a TattooOS admin read the chat", async () => {
    const user = renderPage();
    const card = await open(user, /holiday in january/i);
    expect(card.getByText(`A TattooOS admin read this chat on ${formatDay(CHAT_READ_AT)}.`)).toBeInTheDocument();
    expect(card.queryByRole("link")).not.toBeInTheDocument();
  });

  it("filters by status and date from the address, and Clear filters takes them away", async () => {
    const user = renderPage({ path: "/support-requests?from=2026-12-01&page=3" });
    await waitFor(() => expect(asked[0]).toBe("?from=2026-12-01&page=3&pageSize=20"));
    await user.selectOptions(await screen.findByLabelText("Status"), "Open");
    // A new filter starts at the first page again.
    await waitFor(() => expect(asked.at(-1)).toBe("?status=Open&from=2026-12-01&page=1&pageSize=20"));
    expect(screen.getByTestId("address")).toHaveTextContent("?from=2026-12-01&status=Open");

    page = { items: [], totalCount: 0 };
    await user.selectOptions(screen.getByLabelText("Status"), "Resolved");
    expect(await screen.findByText("Nothing matches these filters.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Clear filters" }));
    expect(await screen.findByText(/no requests yet/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Clear filters" })).toBeDisabled();
  });

  it("goes through the pages, newest first", async () => {
    page = { items: [FROM_CLIENT], totalCount: 41 };
    const user = renderPage();
    expect(await screen.findByText("Page 1 of 3")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Newer" })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "Older" }));
    expect(await screen.findByText("Page 2 of 3")).toBeInTheDocument();
    await waitFor(() => expect(asked.at(-1)).toBe("?page=2&pageSize=20"));
  });

  it("offers another try when the list didn't load", async () => {
    server.use(http.get(LIST, () => new HttpResponse(null, { status: 500 }), { once: true }));
    const user = renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("That didn't load.");
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("My booking disappeared")).toBeInTheDocument();
  });

  it("asks for nothing while a TattooOS admin looks at the studio", () => {
    renderPage({ impersonation: { studioName: "Ink Soul", expiresAt: "2099-01-01T00:00:00Z" } });
    expect(screen.getByText("You can't see a studio's support requests while you're viewing it.")).toBeInTheDocument();
    expect(asked).toEqual([]);
  });
});
