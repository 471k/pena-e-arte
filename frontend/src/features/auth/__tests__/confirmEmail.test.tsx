import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast, Toaster } from "sonner";

import { refetchOnConfirmedEmail } from "@/app/refetchOnConfirmedEmail";
import { appointmentsApi, useGetMyAppointmentsQuery } from "@/features/appointments/appointmentsApi";
import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ConfirmEmailFirst } from "@/features/auth/components/ConfirmEmailFirst";
import { ConfirmEmailNotice } from "@/features/auth/components/ConfirmEmailNotice";
import { toastIfEmailNotConfirmed } from "@/features/auth/confirmEmailToast";
import { switchStudioError } from "@/features/auth/useEnsureActiveStudio";
import uiReducer from "@/features/ui/uiSlice";

/** What the server answers when the account's email isn't confirmed. */
const NOT_CONFIRMED = { status: 422, data: { status: 422, code: "EMAIL_NOT_CONFIRMED", message: "Confirm your email first. We sent a link to it." } };

function tokenFor(emailVerified: boolean, userId = "u1") {
  const claims = {
    sub: userId, email: "ana@test.com", tenant_id: "s1", email_verified: emailVerified, exp: 9_999_999_999,
    "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "client",
  };
  return ["{}", JSON.stringify(claims), "x"].map((part) => btoa(part).replace(/=+$/, "")).join(".");
}

let resent = 0;
let resendStatus = 204;
let resendBody: object | null = null;
let confirmed = false;
let bookingsAsked = 0;
let renewedAs = "u1";

const server = setupServer(
  http.post("http://localhost/api/v1/auth/resend-verification", () => {
    resent += 1;
    return resendBody ? HttpResponse.json(resendBody, { status: resendStatus }) : new HttpResponse(null, { status: resendStatus });
  }),
  http.post("http://localhost/api/v1/auth/refresh", () =>
    HttpResponse.json({ accessToken: tokenFor(confirmed, renewedAs), refreshToken: "next", tokenType: "Bearer" })),
  http.get("http://localhost/api/v1/appointments/mine", () => {
    bookingsAsked += 1;
    return HttpResponse.json([]);
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { resent = 0; resendStatus = 204; resendBody = null; confirmed = false; bookingsAsked = 0; renewedAs = "u1"; });
afterEach(() => { toast.dismiss(); server.resetHandlers(); localStorage.clear(); sessionStorage.clear(); cleanup(); });
afterAll(() => server.close());

/** `null`: a session from before the app kept whether the email is confirmed. */
function makeStore(emailVerified: boolean | null = false) {
  return configureStore({
    reducer: {
      auth: authReducer,
      ui: uiReducer,
      [authApi.reducerPath]: authApi.reducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware, appointmentsApi.middleware, refetchOnConfirmedEmail),
    preloadedState: {
      auth: {
        user: { id: "u1", email: "ana@test.com", emailVerified: emailVerified ?? undefined }, token: tokenFor(false), refreshToken: "first", tenantId: "s1",
        role: "client", pendingReferralCode: null, impersonation: null,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

function show(children: React.ReactNode, store = makeStore()) {
  render(<Provider store={store}>{children}<Toaster /></Provider>);
  return { store, user: userEvent.setup() };
}

const records = <ConfirmEmailNotice about="records" layout="strip" />;
const sendAgain = () => screen.getByRole("button", { name: "Send the link again" });
const check = () => screen.getByRole("button", { name: "I've confirmed it" });

describe("ConfirmEmailNotice", () => {
  it("says where the link went and what waits for it, and can't be closed", () => {
    show(records);
    expect(screen.getByRole("status")).toHaveTextContent(
      "Confirm your email. We sent a link to ana@test.com. If a studio already has bookings or forms for you, they appear here once it's confirmed.");
    expect(screen.getAllByRole("button").map((b) => b.textContent)).toEqual(["Send the link again", "I've confirmed it"]);
  });

  it("names the requests to join a studio for the owner of a solo studio", () => {
    show(<ConfirmEmailNotice about="joinRequests" layout="strip" />);
    expect(screen.getByRole("status")).toHaveTextContent("Requests to join a studio appear here once it's confirmed.");
  });

  it.each([["confirmed", true], ["from a session that doesn't say", null]])("isn't there for an email that is %s", (_case, verified) => {
    show(records, makeStore(verified));
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("isn't there without a session", () => {
    const store = makeStore();
    store.dispatch({ type: "auth/logout" });
    show(records, store);
    expect(screen.queryByText(/confirm your email/i)).not.toBeInTheDocument();
  });

  it("sends the link once more, and says so", async () => {
    const { user } = show(records);
    await user.click(sendAgain());
    expect(await screen.findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
    expect(resent).toBe(1);
  });

  it("says when it couldn't be sent, and lets them try again", async () => {
    resendStatus = 500;
    const { user } = show(records);
    await user.click(sendAgain());
    expect(await screen.findByText("The link couldn't be sent. Try again in a few minutes.")).toBeInTheDocument();
    expect(sendAgain()).toBeEnabled();
  });

  it("says that it's on its way when one was sent a moment ago", async () => {
    resendStatus = 429;
    resendBody = { status: 429, code: "MAIL_JUST_SENT", retryAfterSeconds: 25, message: "We sent it a moment ago. Check your inbox and spam, then try again in half a minute." };
    const { user } = show(records);
    await user.click(sendAgain());
    expect(await screen.findByText(/^We sent it a moment ago\./)).toBeInTheDocument();
    expect(sendAgain()).toBeEnabled();
  });

  it("asks the server again on \"I've confirmed it\", and stays while it isn't", async () => {
    const { user, store } = show(records);
    await user.click(check());
    expect(await screen.findByText("Not confirmed yet. Open the link in the email first.")).toBeInTheDocument();
    expect(store.getState().auth.refreshToken).toBe("next");
    // Sending the link replaces that answer: only one stands there at a time.
    await user.click(sendAgain());
    expect(await screen.findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
    expect(screen.queryByText(/not confirmed yet/i)).not.toBeInTheDocument();
  });

  it("goes once the server says it is, with a word about it", async () => {
    confirmed = true;
    const { user } = show(records);
    await user.click(check());
    expect(await screen.findByText("Your email is confirmed.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Send the link again" })).not.toBeInTheDocument();
  });

  it("says when it couldn't ask", async () => {
    server.use(http.post("http://localhost/api/v1/auth/refresh", () => new HttpResponse(null, { status: 503 })));
    const { user } = show(records);
    await user.click(check());
    expect(await screen.findByText("We couldn't check. Try again in a moment.")).toBeInTheDocument();
  });
});

describe("a session that learns the email is confirmed", () => {
  function Bookings() {
    const { data } = useGetMyAppointmentsQuery();
    return <p>{data ? "bookings are in" : "loading"}</p>;
  }

  it("reads the bookings again, once", async () => {
    confirmed = true;
    const { user } = show(<>{records}<Bookings /></>);
    await screen.findByText("bookings are in");
    expect(bookingsAsked).toBe(1);
    await user.click(check());
    await waitFor(() => expect(bookingsAsked).toBe(2));
  });

  it.each([
    ["the email still isn't", false, "u1"],
    ["it is another person's session", true, "u2"],
  ])("reads nothing again when %s", async (_case, nowConfirmed, userId) => {
    confirmed = nowConfirmed;
    renewedAs = userId;
    const { user, store } = show(<>{records}<Bookings /></>);
    await screen.findByText("bookings are in");
    await user.click(check());
    await waitFor(() => expect(store.getState().auth.refreshToken).toBe("next"));
    expect(bookingsAsked).toBe(1);
  });
});

describe("a request refused until the email is confirmed", () => {
  it("shows the server's sentence and sends the link again", async () => {
    const { user } = show(<ConfirmEmailFirst error={NOT_CONFIRMED} />);
    expect(screen.getByRole("alert")).toHaveTextContent("Confirm your email first. We sent a link to it.");
    await user.click(sendAgain());
    expect(await screen.findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
    expect(resent).toBe(1);
  });

  it.each([["no error", undefined], ["any other refusal", { status: 422, data: { code: "SLOT_TAKEN", message: "Taken." } }]])(
    "shows nothing for %s", (_case, error) => {
      show(<ConfirmEmailFirst error={error} />);
      expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    });

  it("goes once the email is confirmed: the same form can be sent then", () => {
    show(<ConfirmEmailFirst error={NOT_CONFIRMED} />, makeStore(true));
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("in a toast: the sentence with the same button, and nothing for another error", async () => {
    const { user, store } = show(null);
    expect(toastIfEmailNotConfirmed(store.dispatch, { status: 500, data: {} })).toBe(false);
    expect(toastIfEmailNotConfirmed(store.dispatch, NOT_CONFIRMED)).toBe(true);
    expect(await screen.findByText("Confirm your email first. We sent a link to it.")).toBeInTheDocument();
    await user.click(sendAgain());
    expect(await screen.findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
    expect(resent).toBe(1);
  });
});

describe("switchStudioError", () => {
  it.each([
    ["the email isn't confirmed", NOT_CONFIRMED, "Confirm your email first. We sent a link to it."],
    ["the studio has the email for someone else", { status: 409, data: { message: "Ask the studio." } }, "Ask the studio."],
    ["the server failed", { status: 500, data: { message: "Object reference not set" } }, "Couldn't switch studios. Please try again."],
    ["there was no answer", { status: "FETCH_ERROR", error: "x" }, "Couldn't switch studios. Please try again."],
  ])("when %s", (_case, error, sentence) => {
    expect(switchStudioError(error)).toBe(sentence);
  });
});
