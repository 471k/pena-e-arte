import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Provider } from "react-redux";
import authReducer from "@/features/auth/authSlice";
import { GuestRequestForm } from "../components/GuestRequestForm";
import { supportApi } from "../supportApi";
import supportChatReducer from "../supportChatSlice";
import { keepSupportSession } from "../supportSession";

const URL_ = "http://localhost/api/v1/support/guest/requests";
const TEXT = "How do I sign up my studio?";
let captured: { session: string | null; body: unknown }[] = [];
const server = setupServer(
  http.post(URL_, async ({ request }) => {
    captured.push({ session: request.headers.get("X-Support-Session"), body: await request.json() });
    return HttpResponse.json({ id: "fb-1", reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" }, { status: 201 });
  }),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { captured = []; });
afterEach(() => { server.resetHandlers(); sessionStorage.clear(); localStorage.clear(); });
afterAll(() => server.close());

function open(chatId: string | null = null) {
  const store = configureStore({
    reducer: { auth: authReducer, [supportApi.reducerPath]: supportApi.reducer, supportChat: supportChatReducer },
    middleware: (gd) => gd().concat(supportApi.middleware),
    preloadedState: {
      supportChat: {
        owner: "visitor", chatId, draft: "", pictureUrl: null,
        exchanges: chatId ? [{ key: "1", question: TEXT, route: null, pictureUrl: null, answer: null, failure: "error" as const, helpful: null }] : [],
      },
    },
  });
  render(<Provider store={store}><GuestRequestForm /></Provider>);
  return userEvent.setup();
}
const send = () => screen.getByRole("button", { name: "Send message" });
const consent = () => screen.getByRole("checkbox", { name: "We'll use this email only to answer this request" });

describe("a visitor's request to a person", () => {
  it("isn't sent without the tick, an address and a text, and says so at each field", async () => {
    const user = open();
    await user.type(screen.getByLabelText("Your email"), "not an address");
    await user.click(send());

    expect(await screen.findByText("Tick the box, so we may use your email to answer.")).toBeInTheDocument();
    expect(consent()).toHaveAccessibleDescription("Tick the box, so we may use your email to answer.");
    expect(consent()).not.toBeChecked();
    expect(screen.getByLabelText("Your email")).toHaveAccessibleDescription("That doesn't look like an email address.");
    expect(screen.getByLabelText("Message")).toBeInvalid();
    expect(captured).toEqual([]);
  });

  it("is sent with the chat it comes from, and shows its number and that the answer comes by email", async () => {
    keepSupportSession("token-1");
    const user = open("chat-1");
    expect(screen.getByLabelText("Message")).toHaveValue(TEXT);
    await user.type(screen.getByLabelText("Your email"), " visitor@example.test ");
    await user.click(consent());
    await user.click(send());

    expect(await screen.findByText(/^Sent\./)).toHaveTextContent(
      "Sent. The TattooOS team reads it and answers by email. Your number is SR-1A2B3C4D.");
    expect(captured).toEqual([
      { session: "token-1", body: { text: TEXT, email: "visitor@example.test", consent: true, conversationId: "chat-1" } },
    ]);
  });

  it("goes without the chat when that is gone, and keeps everything when it doesn't go through", async () => {
    server.use(
      http.post(URL_, () => new HttpResponse(null, { status: 500 }), { once: true }),
      http.post(URL_, () => HttpResponse.json({ title: "x" }, { status: 404 }), { once: true }),
    );
    const user = open("chat-1");
    await user.type(screen.getByLabelText("Your email"), "visitor@example.test");
    await user.click(consent());
    await user.click(send());
    expect(await screen.findByRole("alert")).toHaveTextContent(/didn't go through/);
    expect(screen.getByLabelText("Your email")).toHaveValue("visitor@example.test");

    await user.click(send());
    expect(await screen.findByText(/^Sent\./)).toBeInTheDocument();
    expect(captured).toEqual([{ session: null, body: { text: TEXT, email: "visitor@example.test", consent: true, conversationId: null } }]);
  });
});
