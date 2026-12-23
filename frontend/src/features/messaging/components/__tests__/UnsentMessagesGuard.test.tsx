import { describe, it, expect, afterEach } from "vitest";
import { act, cleanup, render } from "@testing-library/react";
import { Provider } from "react-redux";
import { setCredentials, logout } from "@/features/auth/authSlice";
import { store } from "@/app/store";
import { Role } from "@/shared/types/roles";
import outboxReducer, { removeOutgoing, type OutgoingMessage } from "../../outboxSlice";
import { UnsentMessagesGuard } from "../UnsentMessagesGuard";

// The app's own store: who sees a message that wasn't sent is decided in app/store.ts.

const MESSAGE: OutgoingMessage = {
  id: "o1", conversationId: "c1", name: "Ana", body: "Private words", photos: [], at: "2026-12-22T09:00:00Z", status: "unanswered",
};
const queue = () => store.dispatch({ type: "outbox/queued", payload: MESSAGE });
/** What a sign-in or a change of studio does. */
const signIn = (id: string, tenantId: string) =>
  store.dispatch(setCredentials({ user: { id, email: "a@test.com" }, token: "fake", tenantId, role: Role.Artist } as Parameters<typeof setCredentials>[0]));
const asksFirst = () => {
  const closing = new Event("beforeunload", { cancelable: true });
  window.dispatchEvent(closing);
  return closing.defaultPrevented;
};
afterEach(() => { cleanup(); store.dispatch(logout()); });

describe("messages that weren't sent", () => {
  it("the browser asks before the tab closes only while there is one", () => {
    render(<Provider store={store}><UnsentMessagesGuard /></Provider>);
    expect(asksFirst()).toBe(false);
    act(() => { queue(); });
    expect(asksFirst()).toBe(true);
    act(() => { store.dispatch(removeOutgoing("o1")); });
    expect(asksFirst()).toBe(false);
  });

  it("are gone after signing out", () => {
    signIn("user-1", "studio-1");
    queue();
    store.dispatch(logout());
    expect(store.getState().outbox).toEqual([]);
  });

  it("stay with the same person at another studio, and are never shown to somebody else", () => {
    signIn("user-1", "studio-1");
    queue();
    signIn("user-1", "studio-2");
    expect(store.getState().outbox).toHaveLength(1);
    signIn("user-2", "studio-1");
    expect(store.getState().outbox).toEqual([]);
  });

  it("are never written to the device", () => {
    queue();
    expect(JSON.stringify({ ...localStorage }) + JSON.stringify({ ...sessionStorage })).not.toContain("Private words");
    expect(outboxReducer(undefined, { type: "@@init" })).toEqual([]);
  });
});
