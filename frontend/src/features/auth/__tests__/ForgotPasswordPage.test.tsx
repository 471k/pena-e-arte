import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ForgotPasswordPage } from "@/features/auth/components/ForgotPasswordPage";

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.post("http://localhost/api/v1/auth/forgot-password", () =>
    HttpResponse.json({ resetToken: null }, { status: 200 }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function renderPage(state: unknown = null) {
  const store = configureStore({
    reducer: {
      auth:                  authReducer,
      [authApi.reducerPath]: authApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware),
  });

  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[{ pathname: "/forgot-password", state }]}>
        <Routes>
          <Route path="/forgot-password" element={<ForgotPasswordPage />} />
          <Route path="/login"           element={<div data-testid="login-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("ForgotPasswordPage", () => {
  it("A11Y3: the title is the page's one h1", () => {
    renderPage();
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Reset your password");
  });

  it("renders the reset-password form", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: "Reset your password" })).toBeInTheDocument();
    expect(screen.getByLabelText(/email/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /send reset link/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /back to sign in/i })).toBeInTheDocument();
    // Boilerplate CardDescription must be gone
    expect(
      screen.queryByText(/enter your email and we.ll send a reset link/i)
    ).not.toBeInTheDocument();
  });

  it("shows email-required error on empty submit", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    expect(await screen.findByText(/email is required/i)).toBeInTheDocument();
  });

  it("shows invalid-email error on bad email format", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "not-valid");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    expect(await screen.findByText(/enter a valid email/i)).toBeInTheDocument();
  });

  it("shows success confirmation after a successful submission", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    // "If": the page never says whether that email has an account.
    expect(await screen.findByRole("heading", { level: 1, name: "Check your email" })).toBeInTheDocument();
    expect(screen.getByText("owner@test.com").parentElement)
      .toHaveTextContent("If owner@test.com has an account, a reset link is on its way. It works for 1 hour.");
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("link", { name: /back to sign in/i })).toBeInTheDocument();
    // Form is gone after success
    expect(screen.queryByRole("button", { name: /send reset link/i })).not.toBeInTheDocument();
  });

  it("a 429 says how long to wait, in the page's own words", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/forgot-password", () =>
        HttpResponse.json({ message: "Too many requests." }, { status: 429 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    expect(await screen.findByText("Too many tries. Wait a minute, then try again.")).toBeInTheDocument();
  });

  it("a 500 says it's our fault", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/forgot-password", () =>
        HttpResponse.json({}, { status: 500 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    expect(await screen.findByText("Something went wrong on our side. Try again in a moment.")).toBeInTheDocument();
  });

  it("shows network-error message when fetch fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/forgot-password", () => HttpResponse.error()),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    expect(await screen.findByText("We can't reach TattooOS. Check your connection, then try again.")).toBeInTheDocument();
  });

  it("does not render the CardDescription subtitle", () => {
    renderPage();
    expect(
      screen.queryByText(/enter your email and we.ll send a reset link/i)
    ).not.toBeInTheDocument();
  });

  it("email field gets aria-invalid=true and aria-describedby on validation error", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /send reset link/i }));
    await screen.findByText(/email is required/i);

    const emailInput = screen.getByLabelText(/email/i);
    expect(emailInput).toHaveAttribute("aria-invalid", "true");
    expect(emailInput).toHaveAttribute("aria-describedby", "email-error");
  });

  it("email error paragraph has role=alert for screen reader announcement", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    const errorEl = await screen.findByText(/email is required/i);
    expect(errorEl).toHaveAttribute("role", "alert");
  });

  it("server error is rendered inside an Alert with role=alert", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/forgot-password", () =>
        HttpResponse.json({ message: "Something went wrong." }, { status: 500 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /send reset link/i }));

    const alertEl = await screen.findByRole("alert");
    expect(alertEl).toHaveTextContent("Something went wrong on our side. Try again in a moment.");
  });

  it("Back to sign in is outside the form, so Enter in the email never follows it", () => {
    renderPage();
    const link = screen.getByRole("link", { name: /back to sign in/i });
    expect(link).toHaveAttribute("href", "/login");
    expect(link.closest("form")).toBeNull();
  });
});

describe("ForgotPasswordPage — the email that was typed on the page before, and sending again (ACCOUNT-PAGES)", () => {
  function countRequests() {
    const emails: unknown[] = [];
    server.use(
      http.post("http://localhost/api/v1/auth/forgot-password", async ({ request }) => {
        emails.push(((await request.json()) as { email: unknown }).email);
        return HttpResponse.json({ resetToken: null });
      }),
    );
    return emails;
  }

  async function sendTo(email: string) {
    const user = userEvent.setup();
    await user.type(screen.getByLabelText(/email/i), email);
    await user.click(screen.getByRole("button", { name: /send reset link/i }));
    await screen.findByRole("heading", { name: "Check your email" });
    return user;
  }

  it("fills in the email carried in the history entry", () => {
    renderPage({ email: "ana@test.com" });
    expect(screen.getByLabelText(/email/i)).toHaveValue("ana@test.com");
  });

  it.each([[null], ["ana@test.com"], [{ email: 42 }], [{ from: "/x" }]])("ignores a history entry that isn't one (%j)", (state) => {
    renderPage(state);
    expect(screen.getByLabelText(/email/i)).toHaveValue("");
  });

  it("the new title takes the keyboard, because the pressed button is gone", async () => {
    renderPage();
    await sendTo("owner@test.com");
    expect(screen.getByRole("heading", { level: 1 })).toHaveFocus();
  });

  it("'Send it again' sends once more to the same email, and says so", async () => {
    const emails = countRequests();
    renderPage();
    const user = await sendTo("owner@test.com");
    expect(screen.queryByText("Sent again.")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Send it again" }));

    expect((await screen.findByText("Sent again.")).closest("[role='status']")).toBeInTheDocument();
    expect(emails).toEqual(["owner@test.com", "owner@test.com"]);
  });

  it("a second send that fails says why, and doesn't say it was sent", async () => {
    renderPage();
    const user = await sendTo("owner@test.com");
    server.use(http.post("http://localhost/api/v1/auth/forgot-password", () => HttpResponse.json({}, { status: 429 })));

    await user.click(screen.getByRole("button", { name: "Send it again" }));

    const message = await screen.findByText("Too many tries. Wait a minute, then try again.");
    expect(message.closest("[role='status']")).toHaveFocus();
    expect(screen.queryByText("Sent again.")).not.toBeInTheDocument();
  });

  it("'Use another email' goes back to the form with the address in it, ready to correct", async () => {
    renderPage();
    const user = await sendTo("ownr@test.com");
    await user.click(screen.getByRole("button", { name: "Use another email" }));
    const field = screen.getByLabelText(/email/i);
    expect(field).toHaveValue("ownr@test.com");
    expect(field).toHaveFocus();
  });
});
