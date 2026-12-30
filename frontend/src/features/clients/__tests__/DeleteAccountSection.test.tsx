import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { clientsApi } from "@/features/clients/clientsApi";
import { DeleteAccountSection } from "@/features/clients/components/DeleteAccountSection";
import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";
import { toast } from "sonner";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
vi.mock("@/shared/utils/downloadAuthenticatedFile", () => ({
  downloadAuthenticatedFile: vi.fn().mockResolvedValue(undefined),
}));

let eraseCalled = false;
const server = setupServer(
  http.post("*/api/v1/clients/me/erase-data", () => {
    eraseCalled = true;
    return new HttpResponse(null, { status: 204 });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  eraseCalled = false;
});
afterAll(() => server.close());

function renderSection(withoutStudio = false) {
  const store = configureStore({
    reducer: { auth: authReducer, [clientsApi.reducerPath]: clientsApi.reducer },
    middleware: (getDefault) => getDefault().concat(clientsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "c@test.com" }, token: "t", tenantId: "s1", role: "client", pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <DeleteAccountSection withoutStudio={withoutStudio} />
      </MemoryRouter>
    </Provider>,
  );
}

describe("DeleteAccountSection", () => {
  it("requires typing DELETE before the confirm button is enabled, then calls the erase API", async () => {
    const user = userEvent.setup();
    renderSection();

    await user.click(screen.getByRole("button", { name: /delete my account/i }));

    const dialog = await screen.findByRole("dialog");
    const confirmButton = within(dialog).getByRole("button", { name: /delete my account/i });
    expect(confirmButton).toBeDisabled();
    expect(eraseCalled).toBe(false);

    await user.type(within(dialog).getByLabelText(/type .* to confirm/i), "DELETE");
    expect(confirmButton).toBeEnabled();

    await user.click(confirmButton);
    await waitFor(() => expect(eraseCalled).toBe(true));
  });

  // EXPORT-WITHOUT-STUDIO: no studio could take it back, so nothing waits thirty days, and the page mustn't say it does.
  describe("for someone who belongs to no studio", () => {
    const RIGHT_AWAY = "Your account and everything in it are deleted right away. This cannot be undone. "
      + "If you left a studio before, your account closes right away and that studio's records about you are deleted after 30 days.";

    async function confirm(user: ReturnType<typeof userEvent.setup>) {
      await user.click(screen.getByRole("button", { name: /^delete my account$/i }));
      const dialog = await screen.findByRole("dialog");
      expect(dialog).toHaveTextContent(RIGHT_AWAY);
      expect(within(dialog).getByRole("button", { name: /exporting a copy of your data/i })).toBeInTheDocument();
      await user.type(within(dialog).getByLabelText(/type .* to confirm/i), "DELETE");
      await user.keyboard("{Tab}{Tab}{Enter}"); // Cancel, then Delete
      return dialog;
    }

    it("says that everything goes right away, and keeps the thirty days for who left a studio", async () => {
      const user = userEvent.setup();
      renderSection(true);
      expect(screen.getByText(RIGHT_AWAY)).toBeInTheDocument();

      await confirm(user);

      await waitFor(() => expect(eraseCalled).toBe(true));
      await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Your account is deleted."));
      expect(document.body).not.toHaveTextContent(/scheduled|grace/);
    });

    it("shows the server's sentence when not everything could be deleted, and keeps the question open", async () => {
      const sentence = "We couldn't delete everything just now. Try again in a few minutes.";
      server.use(http.post("*/api/v1/clients/me/erase-data", () => HttpResponse.json({ message: sentence }, { status: 422 })));
      const user = userEvent.setup();
      renderSection(true);

      const dialog = await confirm(user);

      await waitFor(() => expect(toast.error).toHaveBeenCalledWith(sentence));
      expect(dialog).toBeInTheDocument();
    });
  });

  it("does not call the API when confirmation text is wrong", async () => {
    const user = userEvent.setup();
    renderSection();

    await user.click(screen.getByRole("button", { name: /delete my account/i }));
    const dialog = await screen.findByRole("dialog");
    await user.type(within(dialog).getByLabelText(/type .* to confirm/i), "delete"); // wrong case

    expect(within(dialog).getByRole("button", { name: /delete my account/i })).toBeDisabled();
    expect(eraseCalled).toBe(false);
  });

  it("shows an 'Export my data' button that downloads the export endpoint", async () => {
    const user = userEvent.setup();
    renderSection();

    await user.click(screen.getByRole("button", { name: /export my data/i }));

    expect(downloadAuthenticatedFile).toHaveBeenCalledWith(
      "clients/me/export", "my-data-export.json", "t", "s1",
    );
  });

  it("the delete-confirmation dialog offers a link to export data first", async () => {
    const user = userEvent.setup();
    renderSection();

    await user.click(screen.getByRole("button", { name: /^delete my account$/i }));
    const dialog = await screen.findByRole("dialog");

    await user.click(within(dialog).getByRole("button", { name: /exporting a copy of your data/i }));

    expect(downloadAuthenticatedFile).toHaveBeenCalledWith(
      "clients/me/export", "my-data-export.json", "t", "s1",
    );
  });
});
