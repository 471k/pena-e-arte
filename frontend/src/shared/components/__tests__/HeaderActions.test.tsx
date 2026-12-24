import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { act, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { helpApi } from "@/features/help/helpApi";
import { loadHelpContent } from "@/features/help/loadHelpContent";
import { supportApi } from "@/features/support/supportApi";
import supportChatReducer from "@/features/support/supportChatSlice";
import { onboardingApi } from "@/features/help/onboardingApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import { HeaderActions } from "../HeaderActions";
import { closeAssistant } from "@/features/support/assistantWindow";
import { Role } from "@/shared/types/roles";
import { useAccountMenuActions } from "../accountMenuActions";

// Stands in for the account menu: shows which header actions reach it.
function MenuProbe() {
  const { openHelp, onFeedback } = useAccountMenuActions();
  return (
    <>
      <button type="button" aria-label="User menu" />
      {openHelp && <button type="button" onClick={openHelp}>Probe help</button>}
      {onFeedback && <button type="button" onClick={onFeedback}>Probe feedback</button>}
    </>
  );
}

// The bell has its own slice and API and isn't what's under test; it only has to be there in both states.
vi.mock("@/features/notifications/components/NotificationBell", () => ({
  NotificationBell: () => <button type="button" aria-label="View notifications" />,
}));

let unread = 3;
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/unread-count", () => HttpResponse.json(unread)),
  http.get("http://localhost/api/v1/onboarding/tour-status", () => HttpResponse.json({ hasCompletedTour: true })),
  http.post("http://localhost/api/v1/onboarding/tour-complete", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/support/config", () =>
    HttpResponse.json({ assistantEnabled: false, screenshotsEnabled: false, guestRequestsEnabled: false })),
  http.post("http://localhost/api/v1/help/search-log", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
);
beforeAll(async () => {
  server.listen({ onUnhandledFrame: "error" });
  // Loaded beforehand, so no test pays for the first import.
  await Promise.all([import("@/features/support/components/AssistantWindow"), loadHelpContent()]);
});
afterEach(() => {
  server.resetHandlers();
  unread = 3;
  act(() => closeAssistant());
});
afterAll(() => server.close());

function renderActions(props: { feedback?: boolean; messages?: boolean; role?: Role; impersonation?: object } = {}) {
  const onFeedback = vi.fn();
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [helpApi.reducerPath]: helpApi.reducer,
      [supportApi.reducerPath]: supportApi.reducer,
      supportChat: supportChatReducer,
      [onboardingApi.reducerPath]: onboardingApi.reducer,
      [authApi.reducerPath]: authApi.reducer,
      [feedbackApi.reducerPath]: feedbackApi.reducer,
      [messagingApi.reducerPath]: messagingApi.reducer,
    },
    middleware: (gd) => gd().concat(
      helpApi.middleware, supportApi.middleware, onboardingApi.middleware, authApi.middleware, feedbackApi.middleware, messagingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "o@test.com" }, token: "t", tenantId: "s1", role: props.role ?? Role.Owner, impersonation: props.impersonation ?? null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <HeaderActions
          onFeedback={props.feedback === false ? undefined : onFeedback}
          showMessages={props.messages !== false}
          help={{ ownerTourFacts: { hasArtistProfile: true, showsPublishBanner: false, hasJoinInvite: false } }}
          userMenu={<MenuProbe />}
        />
      </MemoryRouter>
    </Provider>,
  );
  return { onFeedback };
}

const FIXED_LABELS = ["View notifications", "User menu"];

describe("HeaderActions (S05: the header at 200% text; since 24 Dec 2026 without Help and \"More\")", () => {
  it("spaces its controls in px, so 200% text does not double the gaps (320px phone)", () => {
    renderActions();
    const row = screen.getByRole("button", { name: "User menu" }).parentElement!;
    expect(row.className).toContain("gap-[4px]");
    expect(row.className).not.toMatch(/(^| )gap-1( |$)/);
  });

  it("Messages with its unread count, the bell and the account menu are in the header, and nothing else", async () => {
    renderActions();
    const messages = await screen.findByRole("link", { name: "View messages, 3 unread" });
    expect(messages).toHaveAttribute("href", "/messages");
    expect(within(messages).getByText("3")).toBeInTheDocument();

    const row = within(screen.getByRole("button", { name: "User menu" }).parentElement!);
    for (const name of FIXED_LABELS) expect(row.getByRole("button", { name })).toBeInTheDocument();
    // No "More" menu, and neither Help nor feedback (OWNER-DASHBOARD 2.6) as a header icon.
    expect(row.getAllByRole("button").map((b) => b.getAttribute("aria-label") ?? b.textContent))
      .toEqual(["View notifications", "User menu", "Probe help", "Probe feedback"]);
  });

  it("with no unread messages, Messages carries no count", async () => {
    unread = 0;
    renderActions();
    expect((await screen.findByRole("link", { name: "View messages" })).textContent).toBe("");
  });

  it("the admin's header has no Messages", () => {
    renderActions({ feedback: false, messages: false, role: Role.Admin });
    expect(screen.queryByRole("link", { name: /View messages/ })).not.toBeInTheDocument();
    for (const name of FIXED_LABELS) expect(screen.getByRole("button", { name })).toBeInTheDocument();
  });

  it.each([Role.Owner, Role.Artist, Role.Client, Role.Admin])("the help button is outside the header, where the last step of the %s tour points", (role) => {
    renderActions({ role });
    const help = screen.getByRole("button", { name: "Open help" });
    expect(help).toHaveAttribute("data-tour", `${role}-help-button`);
    expect(help.parentElement).toBe(document.body);
  });

  it("Send feedback is the help window's last item: it closes the window and opens the layout's dialog", async () => {
    const user = userEvent.setup();
    const { onFeedback } = renderActions();

    await user.click(screen.getByRole("button", { name: "Open help" }));
    const help = await screen.findByRole("dialog", { name: "Help" });
    // After everything Help lists (its tabs and their panels), the window's last item.
    // (The articles also list one called "Send feedback"; the action is the last button of that name.)
    await within(help).findByRole("tablist");
    const feedback = within(help).getAllByRole("button", { name: "Send feedback" }).at(-1)!;
    const tabs = within(help).getByRole("tablist");
    expect(tabs.compareDocumentPosition(feedback) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    for (const panel of within(help).getAllByRole("tabpanel")) {
      expect(panel.compareDocumentPosition(feedback) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    }
    await user.click(feedback);
    expect(onFeedback).toHaveBeenCalledTimes(1);
    expect(screen.queryByRole("dialog", { name: "Help" })).not.toBeInTheDocument();
  });

  it("the account menu gets Help and feedback from the header", async () => {
    const user = userEvent.setup();
    const { onFeedback } = renderActions();

    await user.click(screen.getByRole("button", { name: "Probe feedback" }));
    expect(onFeedback).toHaveBeenCalledTimes(1);
    await user.click(screen.getByRole("button", { name: "Probe help" }));
    expect(await screen.findByRole("heading", { name: "Help" })).toBeInTheDocument();
  });

  it("without feedback (admin, client), the help window and the account menu offer none", async () => {
    const user = userEvent.setup();
    renderActions({ feedback: false, role: Role.Admin });

    expect(screen.queryByRole("button", { name: "Probe feedback" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Open help" }));
    const help = await screen.findByRole("dialog", { name: "Help" });
    await within(help).findByRole("tablist");
    expect(within(help).queryByRole("button", { name: "Send feedback" })).not.toBeInTheDocument();
  });

  it("while an admin looks at a studio, the account menu offers no Help either (D13)", () => {
    renderActions({ impersonation: { studioId: "s2", studioName: "A studio" } });
    expect(screen.queryByRole("button", { name: "Open help" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Probe help" })).not.toBeInTheDocument();
  });
});
