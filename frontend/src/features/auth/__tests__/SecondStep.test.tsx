import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ClientRegisterPage } from "@/features/auth/components/ClientRegisterPage";
import { LoginPage } from "@/features/auth/components/LoginPage";

// AUTH-SECOND-STEP: what the pages do when the first step was right and the account asks for a code.

const TICKET = "a-ticket";
const base64Url = (value: object) => btoa(JSON.stringify(value)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const TOKENS = {
  accessToken: `${base64Url({ alg: "HS256", typ: "JWT" })}.${base64Url({
    sub: "u-1", email: "owner@test.com", "http://schemas.microsoft.com/ws/2008/06/identity/claims/role": "owner", tenant_id: "t-1", exp: 9_999_999_999,
  })}.sig`,
  refreshToken: "a-refresh-token",
  tokenType: "Bearer",
};

vi.mock("@/shared/components/GoogleSignInButton", () => ({
  GoogleSignInButton: ({ onCredential }: { onCredential: (credential: string) => void }) => (
    <button type="button" onClick={() => onCredential("google-token")}>Continue with Google</button>
  ),
}));

interface Sent { ticket: string; code: string; isRecoveryCode: boolean }
let sent: Sent[] = [];
/** The server's answers to the codes, in order; after them, every code is right. */
let answers: Array<() => Response> = [];

const asksForCode = () => HttpResponse.json({ secondStep: { ticket: TICKET, expiresInSeconds: 300 } });
const refuse = (status: number, code: string, message: string) => () => HttpResponse.json({ status, code, message }, { status });
const WRONG = "That code isn't right. Check the time on your phone and try the newest one.";

const server = setupServer(
  http.post("http://localhost/api/v1/auth/login", asksForCode),
  http.post("http://localhost/api/v1/auth/oauth/login", asksForCode),
  http.post("http://localhost/api/v1/auth/second-step", async ({ request }) => {
    sent.push((await request.json()) as Sent);
    return answers.shift()?.() ?? HttpResponse.json(TOKENS);
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { sent = []; answers = []; });
afterEach(() => { server.resetHandlers(); localStorage.clear(); sessionStorage.clear(); cleanup(); });
afterAll(() => server.close());

function open(path = "/login") {
  const store = configureStore({
    reducer: { auth: authReducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(authApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[path]}>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/client-register" element={<ClientRegisterPage />} />
          <Route path="/dashboard" element={<div data-testid="owner-home" />} />
          <Route path="/schedule" element={<div data-testid="schedule" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

/** Up to the page that asks for the code. */
async function firstStep(path?: string) {
  const user = userEvent.setup();
  const store = open(path);
  await user.type(screen.getByLabelText(/email/i), "owner@test.com");
  await user.type(screen.getByLabelText("Password"), "Secret123");
  await user.click(screen.getByRole("button", { name: "Sign in" }));
  await screen.findByRole("heading", { level: 1, name: "Enter your code" });
  return { user, store };
}

const codeField = () => screen.getByLabelText("Code");

describe("the second step of signing in", () => {
  it("signs nobody in before the code, and sends the six digits by itself", async () => {
    const { user, store } = await firstStep();
    expect(codeField()).toHaveFocus();
    expect(codeField()).toHaveAttribute("inputmode", "numeric");
    expect(codeField()).toHaveAttribute("autocomplete", "one-time-code");
    expect(store.getState().auth.token).toBeNull();
    expect(localStorage.length + sessionStorage.length).toBe(0);

    await user.type(codeField(), "123456");

    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
    expect(sent).toEqual([{ ticket: TICKET, code: "123456", isRecoveryCode: false }]);
  });

  it("takes a pasted code with a space, and goes where the link wanted to", async () => {
    const { user } = await firstStep("/login?redirect=%2Fschedule");
    await user.click(codeField());
    await user.paste("123 456");

    expect(await screen.findByTestId("schedule")).toBeInTheDocument();
    expect(sent.map((s) => s.code)).toEqual(["123456"]);
  });

  it("keeps the choice made under \"Keep me signed in\"", async () => {
    const user = userEvent.setup();
    open();
    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "Secret123");
    await user.click(screen.getByLabelText("Keep me signed in"));
    await user.click(screen.getByRole("button", { name: "Sign in" }));
    await user.type(await screen.findByLabelText("Code"), "123456");

    await screen.findByTestId("owner-home");
    expect(JSON.stringify({ ...localStorage })).not.toContain(TOKENS.refreshToken);
    expect(JSON.stringify({ ...sessionStorage })).toContain(TOKENS.refreshToken);
  });

  it("a wrong code is said, the field is empty again and has the keyboard", async () => {
    answers = [refuse(422, "TWO_STEP_WRONG_CODE", WRONG)];
    const { user } = await firstStep();
    await user.type(codeField(), "111111");

    expect(await screen.findByRole("alert")).toHaveTextContent(WRONG);
    expect(codeField()).toHaveValue("");
    expect(codeField()).toHaveFocus();
    expect(codeField()).toHaveAccessibleDescription(WRONG);

    await user.type(codeField(), "222222");
    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
  });

  it("says how long to wait after several wrong codes", async () => {
    const wait = "Too many wrong codes. Wait half a minute, then try again.";
    answers = [refuse(429, "CODE_TOO_SOON", wait)];
    const { user } = await firstStep();
    await user.type(codeField(), "111111");

    expect(await screen.findByText(wait)).toBeInTheDocument();
  });

  it("without a connection the code stays, and the button sends it again", async () => {
    answers = [() => HttpResponse.error()];
    const { user } = await firstStep();
    await user.type(codeField(), "123456");

    expect(await screen.findByRole("alert")).toHaveTextContent("We can't reach TattooOS.");
    expect(codeField()).toHaveValue("123456");
    await user.click(screen.getByRole("button", { name: "Sign in" }));
    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
    expect(sent).toHaveLength(2);
  });

  it("when the time is over, the sign-in form says so, with the email and without the password", async () => {
    answers = [refuse(422, "SECOND_STEP_OVER", "This took too long. Sign in again.")];
    const { user } = await firstStep();
    await user.type(codeField(), "123456");

    const message = await screen.findByText("This took too long. Sign in again.");
    await waitFor(() => expect(message.closest("[tabindex='-1']")).toHaveFocus());
    expect(screen.getByLabelText(/email/i)).toHaveValue("owner@test.com");
    expect(screen.getByLabelText("Password")).toHaveValue("");
  });

  it("takes a recovery code with the button, not by itself", async () => {
    const { user } = await firstStep();
    await user.type(codeField(), "12");
    await user.click(screen.getByRole("button", { name: "Use a recovery code instead" }));

    const field = screen.getByLabelText("Recovery code");
    expect(field).toHaveFocus();
    expect(field).toHaveValue("");
    await user.type(field, "4F7K-9QXM-2B6T-HW3Z");
    expect(sent).toEqual([]);
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
    expect(sent).toEqual([{ ticket: TICKET, code: "4F7K-9QXM-2B6T-HW3Z", isRecoveryCode: true }]);
  });

  it("the button without a whole code asks the server nothing", async () => {
    const { user } = await firstStep();
    await user.type(codeField(), "123");
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    expect(screen.getByRole("alert")).toHaveTextContent("Type the six digits from your app.");
    expect(codeField()).toHaveFocus();
    expect(sent).toEqual([]);
  });

  it("\"Back to sign in\" leads back", async () => {
    const { user } = await firstStep();
    await user.click(screen.getByRole("button", { name: "Back to sign in" }));
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Sign in");
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it.each(["/login", "/client-register"])("asks after Google too, on %s", async (path) => {
    const user = userEvent.setup();
    open(path);
    await user.click(screen.getByRole("button", { name: "Continue with Google" }));
    await user.type(await screen.findByLabelText("Code"), "123456");

    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
  });
});
