import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer, { setCredentials } from "@/features/auth/authSlice";
import { authApi, type TwoStepStatus } from "@/features/auth/authApi";
import { TwoStepSection } from "@/features/auth/components/twoStep/TwoStepSection";
import { Role } from "@/shared/types/roles";

// AUTH-SECOND-STEP: one's own two-step sign-in on the page with the signed-in devices.

const API = "http://localhost/api/v1/auth/two-step";
const KEY = "ABCD EFGH IJKL MNOP QRST UVWX YZ23 4567";
const CODES = Array.from({ length: 10 }, (_, i) => `AAAA-BBBB-CCCC-DDD${i}`);
const OFF: TwoStepStatus = { isOffered: true, on: false, since: null, recoveryCodesLeft: 0, canTurnOff: false, hasPassword: true, isRequired: false };
// "On since" is a day in the reader's zone: noon there, whatever zone the tests run in
const SINCE: string = new Date(2026, 11, 20, 12).toISOString();
const ON: TwoStepStatus = { ...OFF, on: true, since: SINCE, recoveryCodesLeft: 10, canTurnOff: true };

vi.mock("@/shared/components/GoogleSignInButton", () => ({
  GoogleSignInButton: ({ onCredential }: { onCredential: (credential: string) => void }) => (
    <button type="button" onClick={() => onCredential("google-token")}>Continue with Google</button>
  ),
}));

let status: TwoStepStatus = OFF;
let sent: Array<{ to: string; body: unknown }> = [];
let refusal: { code: string | null; message: string } | null = null;

const answer = (to: string, body: object | null) =>
  http.post(`${API}/${to}`, async ({ request }) => {
    sent.push({ to, body: await request.json() });
    if (refusal) {
      const { code, message } = refusal;
      refusal = null;
      return HttpResponse.json({ status: 422, code, message }, { status: 422 });
    }
    if (to === "confirm") status = ON;
    if (to === "turn-off") status = OFF;
    return body ? HttpResponse.json(body) : new HttpResponse(null, { status: 204 });
  });

const server = setupServer(
  http.get(API, () => HttpResponse.json(status)),
  answer("setup", { qrCode: "data:image/png;base64,AAAA", key: KEY }),
  answer("confirm", { codes: CODES }),
  answer("turn-off", null),
  answer("recovery-codes", { codes: CODES }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { sent = []; refusal = null; status = OFF; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function open(now: TwoStepStatus, mayHaveIt = true, emailVerified = true) {
  status = now;
  const store = configureStore({
    reducer: { auth: authReducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(authApi.middleware),
    preloadedState: {
      auth: { ...authReducer(undefined, { type: "init" }), user: { id: "u-1", email: "owner@test.example", emailVerified } },
    },
  });
  render(<Provider store={store}><TwoStepSection mayHaveIt={mayHaveIt} /></Provider>);
  return { user: userEvent.setup(), store };
}

const button = (name: string) => screen.getByRole("button", { name });

describe("two-step sign-in", () => {
  it("is switched on with the password, the app and a tick under the recovery codes", async () => {
    const { user } = open(OFF);
    await user.click(await screen.findByRole("button", { name: "Turn on" }));
    expect(screen.getByRole("heading", { name: "Turn on two-step sign-in" })).toHaveFocus();
    await user.type(screen.getByLabelText("Your password"), "Secret123");
    await user.click(button("Continue"));

    expect(await screen.findByRole("img", { name: "QR code for your authenticator app" })).toHaveAttribute("src", "data:image/png;base64,AAAA");
    expect(screen.getByText(KEY)).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Connect your app" })).toHaveFocus();
    await user.type(screen.getByLabelText("Code from your app"), "123456");
    await user.click(button("Connect"));

    const list = await screen.findByRole("list", { name: "Recovery codes" });
    expect(within(list).getAllByRole("listitem").map((li) => li.textContent)).toEqual(CODES);
    expect(button("Done")).toHaveAttribute("aria-disabled", "true");
    await user.click(button("Done"));
    expect(list).toBeInTheDocument();

    await user.click(screen.getByLabelText("I've saved these codes"));
    await user.click(button("Done"));

    expect(screen.queryByText(CODES[0])).not.toBeInTheDocument();
    expect(screen.queryByText(KEY)).not.toBeInTheDocument();
    const done = screen.getByText("Two-step sign-in is on. Your other devices were signed out.");
    await waitFor(() => expect(done.closest("[tabindex='-1']")).toHaveFocus());
    expect(await screen.findByText(/^On since 20 Dec 2026\./)).toBeInTheDocument();
    expect(sent).toEqual([
      { to: "setup", body: { proof: { password: "Secret123" } } },
      { to: "confirm", body: { code: "123456" } },
    ]);
  });

  it("copies the codes, and the key without its spaces", async () => {
    const { user } = open(OFF);
    const copied = vi.spyOn(navigator.clipboard, "writeText");
    await user.click(await screen.findByRole("button", { name: "Turn on" }));
    await user.type(screen.getByLabelText("Your password"), "Secret123");
    await user.click(button("Continue"));
    await user.click(await screen.findByRole("button", { name: "Copy the key" }));
    expect(copied).toHaveBeenLastCalledWith(KEY.replace(/ /g, ""));
    expect(await screen.findByText("Copied.")).toBeInTheDocument();

    await user.type(screen.getByLabelText("Code from your app"), "123456");
    await user.click(button("Connect"));
    await user.click(await screen.findByRole("button", { name: "Copy" }));
    expect(copied).toHaveBeenLastCalledWith(CODES.join("\n"));

    copied.mockRejectedValueOnce(new Error("no clipboard"));
    await user.click(button("Copy"));
    expect(await screen.findByText(/It couldn't be copied\./)).toBeInTheDocument();
  });

  it("a wrong password or code is said, and the right field has the keyboard", async () => {
    const { user } = open(ON);
    await user.click(await screen.findByRole("button", { name: "Turn off two-step sign-in" }));
    await user.click(button("Turn off"));
    expect(screen.getByText("Enter your password.")).toBeInTheDocument();
    expect(screen.getByText("Enter the six digits.")).toBeInTheDocument();
    expect(screen.getByLabelText("Your password")).toHaveFocus();
    expect(sent).toEqual([]);

    refusal = { code: null, message: "Incorrect password." };
    await user.type(screen.getByLabelText("Your password"), "Wrong1");
    await user.type(screen.getByLabelText("Code from your app"), "111111");
    await user.click(button("Turn off"));
    expect(await screen.findByText("Incorrect password.")).toBeInTheDocument();
    expect(screen.getByLabelText("Your password")).toHaveFocus();
    expect(screen.getByLabelText("Code from your app")).toHaveValue("111111");

    refusal = { code: "TWO_STEP_WRONG_CODE", message: "That code isn't right." };
    await user.click(button("Turn off"));
    expect(await screen.findByText("That code isn't right.")).toBeInTheDocument();
    expect(screen.getByLabelText("Code from your app")).toHaveFocus();
    expect(screen.getByLabelText("Code from your app")).toHaveValue("");
  });

  it("an email that isn't confirmed comes first, and the link can be sent again here", async () => {
    let links = 0;
    server.use(http.post("http://localhost/api/v1/auth/resend-verification", () => { links += 1; return HttpResponse.json({ alreadyVerified: false }); }));
    const { user } = open(OFF, true, false);
    await user.click(await screen.findByRole("button", { name: "Turn on" }));
    refusal = { code: "EMAIL_NOT_CONFIRMED", message: "Confirm your email first. We sent a link to it." };
    await user.type(screen.getByLabelText("Your password"), "Password1!");
    await user.click(button("Continue"));

    expect(await screen.findByRole("alert")).toHaveTextContent("Confirm your email first. We sent a link to it.");
    await user.click(button("Send the link again"));
    expect(await screen.findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
    expect(links).toBe(1);

    // Confirmed in the email's own tab: the same button goes on, and what was typed is still there.
    await user.click(button("Continue"));
    expect(await screen.findByTestId("two-step-key")).toBeInTheDocument();
    expect(screen.queryByText(/Confirm your email first/)).not.toBeInTheDocument();
  });

  it("is switched off with the password and a code", async () => {
    const { user } = open(ON);
    await user.click(await screen.findByRole("button", { name: "Turn off two-step sign-in" }));
    await user.type(screen.getByLabelText("Your password"), "Secret123");
    await user.type(screen.getByLabelText("Code from your app"), "123456");
    await user.click(button("Turn off"));

    expect(await screen.findByText("Two-step sign-in is off.")).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: "Turn on" })).toBeInTheDocument();
    expect(sent).toEqual([{ to: "turn-off", body: { proof: { password: "Secret123" }, code: "123456", isRecoveryCode: false } }]);
  });

  it("makes new codes with a recovery code, and moves to another phone with one", async () => {
    const { user } = open(ON);
    await user.click(await screen.findByRole("button", { name: "Make new recovery codes" }));
    await user.type(screen.getByLabelText("Your password"), "Secret123");
    await user.click(button("Use a recovery code instead"));
    await user.type(screen.getByLabelText("Recovery code"), CODES[0]);
    await user.click(button("Make new codes"));
    await screen.findByRole("list", { name: "Recovery codes" });
    await user.click(screen.getByLabelText("I've saved these codes"));
    await user.click(button("Done"));

    await user.click(button("Use another phone"));
    await user.type(screen.getByLabelText("Your password"), "Secret123");
    await user.type(screen.getByLabelText("Code from your app"), "123456");
    await user.click(button("Continue"));
    await screen.findByRole("heading", { name: "Connect your app" });

    expect(sent).toEqual([
      { to: "recovery-codes", body: { proof: { password: "Secret123" }, code: CODES[0], isRecoveryCode: true } },
      { to: "setup", body: { proof: { password: "Secret123" }, code: "123456", isRecoveryCode: false } },
    ]);
  });

  it("an account without a password shows itself with Google", async () => {
    const { user } = open({ ...ON, hasPassword: false });
    await user.click(await screen.findByRole("button", { name: "Turn off two-step sign-in" }));
    expect(screen.queryByLabelText("Your password")).not.toBeInTheDocument();

    await user.click(button("Continue with Google"));
    expect(screen.getByText("Enter the six digits.")).toBeInTheDocument();
    expect(sent).toEqual([]);

    await user.type(screen.getByLabelText("Code from your app"), "123456");
    await user.click(button("Continue with Google"));
    expect(await screen.findByText("Two-step sign-in is off.")).toBeInTheDocument();
    expect(sent).toEqual([{ to: "turn-off", body: { proof: { provider: "google", idToken: "google-token" }, code: "123456", isRecoveryCode: false } }]);
  });

  it("\"Cancel\" changes nothing and gives the keyboard back to the button", async () => {
    const { user } = open(OFF);
    await user.click(await screen.findByRole("button", { name: "Turn on" }));
    await user.click(button("Cancel"));
    await waitFor(() => expect(button("Turn on")).toHaveFocus());
    expect(sent).toEqual([]);
  });

  it.each([[4, "4 recovery codes left. Use one when you don't have your phone."], [3, "3 recovery codes left. Make new ones while you still have your phone."],
    [1, "1 recovery code left. Make new ones while you still have your phone."], [0, "No recovery codes left. Make new ones while you still have your phone."],
  ] as const)("with %i codes left it says so", async (left, words) => {
    open({ ...ON, recoveryCodesLeft: left });
    expect(await screen.findByText(words)).toBeInTheDocument();
  });

  it("an admin can't switch it off", async () => {
    open({ ...ON, canTurnOff: false });
    await screen.findByRole("button", { name: "Use another phone" });
    expect(screen.queryByRole("button", { name: "Turn off two-step sign-in" })).not.toBeInTheDocument();
  });

  it("who isn't offered it sees nothing, unless it is on", async () => {
    const { store } = open({ ...OFF, isOffered: false }, false);
    await waitFor(() => expect(authApi.endpoints.getTwoStepStatus.select()(store.getState()).isSuccess).toBe(true));
    expect(screen.queryByText("Two-step sign-in")).not.toBeInTheDocument();

    cleanup();
    open({ ...ON, isOffered: false }, false);
    expect(await screen.findByText("Two-step sign-in")).toBeInTheDocument();
  });

  // The token in hand still says that nothing was checked, so without a new one the next page would lead back here.
  it.each([true, false])("renews the session as soon as the app is connected, where it is required (%s)", async (isRequired) => {
    const claims = { sub: "admin-1", email: "admin@example.com", "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "admin", exp: 4_000_000_000 };
    const token = `e30.${btoa(JSON.stringify(claims))}.sig`;
    let renewals = 0;
    server.use(http.post("http://localhost/api/v1/auth/refresh", () => {
      renewals++;
      return HttpResponse.json({ accessToken: token, refreshToken: "second", tokenType: "Bearer" });
    }));
    const { user, store } = open({ ...OFF, isRequired });
    store.dispatch(setCredentials({ token, refreshToken: "first", tenantId: null, role: Role.Admin, user: { id: "admin-1", email: "admin@example.com" } }));
    await user.click(await screen.findByRole("button", { name: "Turn on" }));
    await user.type(screen.getByLabelText("Your password"), "Password1!");
    await user.click(button("Continue"));
    await user.type(await screen.findByLabelText("Code from your app"), "123456");
    await user.click(button("Connect"));

    expect(await screen.findByRole("list", { name: "Recovery codes" })).toBeInTheDocument();
    if (isRequired) await waitFor(() => expect(store.getState().auth.refreshToken).toBe("second"));
    expect(renewals).toBe(isRequired ? 1 : 0);
    expect(screen.getByRole("list", { name: "Recovery codes" })).toBeInTheDocument();
  });

  it("when it can't be loaded, only those it is offered to are told, with a way to try again", async () => {
    server.use(http.get(API, () => new HttpResponse(null, { status: 500 }), { once: true }));
    const { user } = open(OFF);
    await user.click(await screen.findByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("button", { name: "Turn on" })).toBeInTheDocument();

    cleanup();
    server.use(http.get(API, () => new HttpResponse(null, { status: 500 })));
    const { store } = open(OFF, false);
    await waitFor(() => expect(authApi.endpoints.getTwoStepStatus.select()(store.getState()).isError).toBe(true));
    expect(screen.queryByText("Two-step sign-in")).not.toBeInTheDocument();
  });
});
