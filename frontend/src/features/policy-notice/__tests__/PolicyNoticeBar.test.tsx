import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Toaster } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { policyNoticeApi, type PolicyNotice } from "../policyNoticeApi";
import { PolicyNoticeBar } from "../components/PolicyNoticeBar";

const MINE = "http://localhost/api/v1/policy-notice";
const NOTICE: PolicyNotice = {
  key: "privacy-2027-01", // gitleaks:allow
  effectiveDate: "2027-01-05",
  message: "Our Privacy Policy changes on 5 January 2027. It now covers support requests and their pictures. We’ll also ask before using Meta’s ad cookies, and they stay off unless you allow them.",
};
const SAVE_FAILED = "Couldn't save that. Please try again.";

let asked = 0;
let closed: unknown[] = [];
const server = setupServer(
  http.get(MINE, () => { asked += 1; return HttpResponse.json(NOTICE); }),
  http.post(`${MINE}/dismiss`, async ({ request }) => { closed.push(await request.json()); return new HttpResponse(null, { status: 204 }); }),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { asked = 0; closed = []; });
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function renderBar(auth: Record<string, unknown> = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [policyNoticeApi.reducerPath]: policyNoticeApi.reducer },
    middleware: (gd) => gd().concat(policyNoticeApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "someone@example.test" }, token: "fake", tenantId: "s1", role: "client", impersonation: null, ...auth } as any,
    },
  });
  render(<Provider store={store}><PolicyNoticeBar /><Toaster /></Provider>);
  return { user: userEvent.setup(), store };
}
const bar = () => screen.queryByRole("status");
/** The question to the server is over, whatever the answer was. */
const answered = (store: ReturnType<typeof renderBar>["store"]) => waitFor(() =>
  expect(policyNoticeApi.endpoints.getPolicyNotice.select()(store.getState()).status).toMatch(/fulfilled|rejected/));

describe("PolicyNoticeBar", () => {
  it("shows the server's words and one button", async () => {
    renderBar();
    expect(await screen.findByRole("status")).toHaveTextContent(NOTICE.message);
    expect(screen.getByRole("button", { name: "Got it" })).toHaveClass("min-h-11");
  });

  it("says its height to the page, and takes it back when it goes", async () => {
    vi.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockReturnValue(61);
    const { user } = renderBar();
    await screen.findByRole("status");
    expect(document.documentElement.style.getPropertyValue("--policy-notice-h")).toBe("61px");
    await user.click(screen.getByRole("button", { name: "Got it" }));
    expect(document.documentElement.style.getPropertyValue("--policy-notice-h")).toBe("");
    vi.restoreAllMocks();
  });

  it("goes at once when closed, before the server has answered", async () => {
    let answer: () => void = () => {};
    server.use(http.post(`${MINE}/dismiss`, async ({ request }) => {
      closed.push(await request.json());
      await new Promise<void>((resolve) => { answer = resolve; });
      return new HttpResponse(null, { status: 204 });
    }));
    const { user } = renderBar();
    await user.click(await screen.findByRole("button", { name: "Got it" }));
    expect(bar()).not.toBeInTheDocument();
    await waitFor(() => expect(closed).toEqual([{ key: NOTICE.key }]));
    answer();
    expect(bar()).not.toBeInTheDocument();
    expect(screen.queryByText(SAVE_FAILED)).not.toBeInTheDocument();
  });

  it("comes back and says so when the server didn't keep it", async () => {
    server.use(http.post(`${MINE}/dismiss`, () => new HttpResponse(null, { status: 500 })));
    const { user } = renderBar();
    await user.click(await screen.findByRole("button", { name: "Got it" }));
    expect(await screen.findByText(SAVE_FAILED)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Got it" })).toBeInTheDocument();
  });

  it.each([
    ["there is no notice, or this person closed it", () => new HttpResponse(null, { status: 204 })],
    ["the server fails", () => new HttpResponse(null, { status: 500 })],
    ["the server can't be reached", () => HttpResponse.error()],
  ])("shows nothing, and no message, when %s", async (_when, answer) => {
    server.use(http.get(MINE, answer));
    const { store } = renderBar();
    await answered(store);
    expect(bar()).not.toBeInTheDocument();
    expect(document.querySelector("[data-sonner-toast]")).toBeNull();
  });

  it("shows nothing while it loads", async () => {
    const arrived = vi.fn();
    server.use(http.get(MINE, () => { arrived(); return new Promise<never>(() => {}); }));
    renderBar();
    await waitFor(() => expect(arrived).toHaveBeenCalled()); // or it would be answered during the next test
    expect(bar()).not.toBeInTheDocument();
  });

  it.each([
    ["an admin looks at a studio", { role: "owner", impersonation: { sessionId: "i1", studioName: "Test" } }],
    ["nobody is signed in", { role: null, token: null, user: null, tenantId: null }],
  ])("doesn't even ask while %s", async (_when, auth) => {
    renderBar(auth);
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(asked).toBe(0);
    expect(bar()).not.toBeInTheDocument();
  });
});
