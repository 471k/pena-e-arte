import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ChangePasswordPage } from "@/features/auth/components/ChangePasswordPage";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); });
afterAll(() => server.close());

async function change(status: number, body: object) {
  server.use(http.patch("http://localhost/api/v1/auth/change-password", () => HttpResponse.json(body, { status })));
  const store = configureStore({
    reducer: { auth: authReducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(authApi.middleware),
  });
  render(<Provider store={store}><MemoryRouter><ChangePasswordPage /></MemoryRouter></Provider>);
  const user = userEvent.setup();
  await user.type(screen.getByLabelText("Current password"), "Password1!");
  await user.type(screen.getByLabelText("New password"), "Another2!");
  await user.type(screen.getByLabelText("Confirm new password"), "Another2!");
  await user.click(screen.getByRole("button", { name: /change password|update password|save/i }));
}

describe("ChangePasswordPage", () => {
  it("says how long to wait after too many wrong passwords", async () => {
    const message = "Too many wrong tries. Wait 2 minutes, then try again, or reset your password.";
    await change(429, { status: 429, code: "SIGN_IN_TOO_SOON", message });
    await vi.waitFor(() => expect(toast.error).toHaveBeenCalledWith(message));
  });

  it("points at the current password when that is what was wrong", async () => {
    await change(422, { status: 422, message: "Incorrect password." });
    await vi.waitFor(() => expect(toast.error).toHaveBeenCalledWith("Failed to change password. Check your current password."));
  });
});
