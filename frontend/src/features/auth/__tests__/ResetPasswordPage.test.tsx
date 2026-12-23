import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ResetPasswordPage } from "@/features/auth/components/ResetPasswordPage";

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.post("http://localhost/api/v1/auth/reset-password", () =>
    new HttpResponse(null, { status: 204 }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function renderPage(search = "?email=owner%40test.com&token=tok123") {
  const store = configureStore({
    reducer: {
      auth:                  authReducer,
      [authApi.reducerPath]: authApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware),
  });

  const router = createMemoryRouter(
    [
      { path: "/reset-password",  element: <ResetPasswordPage /> },
      { path: "/login",           element: <div data-testid="login-page" /> },
      { path: "/forgot-password", element: <div data-testid="forgot-password-page" /> },
    ],
    { initialEntries: [`/reset-password${search}`] },
  );
  const { container } = render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return { store, container, router };
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("ResetPasswordPage", () => {
  it.each([
    ["with a reset link", "?email=owner%40test.com&token=tok123", "Choose a new password"],
    ["without a token", "?email=owner%40test.com", "This link no longer works"],
  ])("A11Y3: the title is the page's one h1 (%s)", (_label, search, title) => {
    renderPage(search);
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent(title);
  });

  it("renders the reset-password form", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: "Choose a new password" })).toBeInTheDocument();
    expect(screen.getByLabelText("New password")).toBeInTheDocument();
    expect(screen.getByLabelText("Confirm password")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Save new password" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /back to sign in/i })).toBeInTheDocument();
  });

  it("the token is never in a field, visible or hidden, nor anywhere in the page", () => {
    const { container } = renderPage("?email=owner%40test.com&token=my-reset-token");

    expect(screen.queryByLabelText(/reset token/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/reset token/i)).not.toBeInTheDocument();
    expect(Array.from(container.querySelectorAll("input")).map((input) => input.value)).not.toContain("my-reset-token");
    expect(container.innerHTML).not.toContain("my-reset-token");
  });

  it("sends the link's email and token with the new password", async () => {
    let body: unknown = null;
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderPage("?email=owner%40test.com&token=my-reset-token");
    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));
    await screen.findByTestId("login-page");
    expect(body).toEqual({ email: "owner@test.com", token: "my-reset-token", newPassword: "ValidPass1!" });
  });

  it("shows whose password it is as text, with nothing to edit, and keeps it for a password manager", () => {
    const { container } = renderPage("?email=owner%40test.com&token=my-reset-token");

    expect(screen.getByText("owner@test.com").parentElement).toHaveTextContent(/^For owner@test.com$/);
    expect(screen.queryByLabelText(/^email$/i)).not.toBeInTheDocument();
    const forManager = container.querySelector<HTMLInputElement>("input[autocomplete='username']");
    expect(forManager).toHaveValue("owner@test.com");
    expect(forManager).toHaveAttribute("aria-hidden", "true");
    expect(forManager).toHaveAttribute("tabindex", "-1");
    expect(forManager).toHaveAttribute("readonly");
  });

  it("a link without the email asks for it, and carries what was typed when a new link is needed", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", () =>
        HttpResponse.json({ status: 422, message: "x", code: "RESET_TOKEN_INVALID" }, { status: 422 }),
      ),
    );
    const user = userEvent.setup();
    const { router } = renderPage("?token=tok123");

    await user.type(screen.getByLabelText("Email"), "ana@test.com");
    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));
    await user.click(await screen.findByRole("button", { name: "Send a new link" }));

    expect(router.state.location.pathname + router.state.location.search).toBe("/forgot-password");
    expect(router.state.location.state).toEqual({ email: "ana@test.com" });
  });

  it("without a token there is no form, only the way to a new link, with the email carried out of the address", async () => {
    const user = userEvent.setup();
    const { router } = renderPage("?email=owner%40test.com");

    expect(screen.queryByLabelText("New password")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Save new password" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Send a new link" }));

    expect(screen.getByTestId("forgot-password-page")).toBeInTheDocument();
    expect(router.state.location.pathname + router.state.location.search).toBe("/forgot-password");
    expect(router.state.location.state).toEqual({ email: "owner@test.com" });
  });

  it("shows password-min-length error when new password is too short", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "short");
    await user.type(screen.getByLabelText("Confirm password"), "short");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByText(/password must be at least 8 characters/i)).toBeInTheDocument();
  });

  it("shows password-mismatch error when passwords differ", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "DifferentPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByText(/passwords do not match/i)).toBeInTheDocument();
  });

  it("shows a live password-match indicator as the user types", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1");
    expect(await screen.findByText(/doesn't match yet/i)).toBeInTheDocument();

    await user.type(screen.getByLabelText("Confirm password"), "!");
    expect(await screen.findByText(/^passwords match$/i)).toBeInTheDocument();
  });

  it("a saved password leads to sign-in, which says it is changed; Back doesn't return to the used link", async () => {
    const user = userEvent.setup();
    const { router } = renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByTestId("login-page")).toBeInTheDocument();
    expect(router.state.location.pathname + router.state.location.search).toBe("/login?reason=password_changed");
    expect(router.state.historyAction).toBe("REPLACE");
  });

  it("RESET_TOKEN_INVALID: the page says the link is over and offers a new one", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", () =>
        HttpResponse.json(
          { status: 422, message: "This reset link is invalid or has expired.", code: "RESET_TOKEN_INVALID" },
          { status: 422 },
        ),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    const heading = await screen.findByRole("heading", { level: 1, name: "This link no longer works" });
    expect(heading).toHaveFocus(); // the pressed button is gone
    expect(screen.getByText(/Reset links work once, for 1.hour\. We can send you a new one\./)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Send a new link" })).toBeInTheDocument();
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });

  it("shows the raw server message for non-token failures (e.g. password policy)", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", () =>
        HttpResponse.json({ status: 422, message: "Passwords must have at least one non alphanumeric character." }, { status: 422 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByText(/passwords must have at least one non alphanumeric character/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Send a new link" })).not.toBeInTheDocument();
  });

  it("falls back to generic error when body has no message", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", () =>
        HttpResponse.json({}, { status: 400 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByText("Something went wrong on our side. Try again in a moment.")).toBeInTheDocument();
  });

  it("shows network-error message when fetch fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/reset-password", () => HttpResponse.error()),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText("New password"), "ValidPass1!");
    await user.type(screen.getByLabelText("Confirm password"), "ValidPass1!");
    await user.click(screen.getByRole("button", { name: "Save new password" }));

    expect(await screen.findByText("We can't reach TattooOS. Check your connection, then try again.")).toBeInTheDocument();
  });
});
