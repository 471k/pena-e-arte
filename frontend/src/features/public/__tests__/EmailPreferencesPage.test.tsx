import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { marketingApi, type EmailPreferencesByLink } from "@/features/public/marketingApi";
import { EmailPreferencesPage } from "@/features/public/components/EmailPreferencesPage";
import { readPreferenceTokenFromHash } from "@/features/public/emailPreferencesLink";

const READ_URL = "http://localhost/api/v1/public/email-preferences/read";
const SAVE_URL = "http://localhost/api/v1/public/email-preferences";

const ACTIVE: EmailPreferencesByLink = {
  status:                  "Active",
  studioName:              "Ink Test",
  automaticReminderEmails: true,
  studioReminderEmails:    false,
  campaignEmails:          true,
};

let readBody: unknown = null;
let saveBody: unknown = null;
const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { cleanup(); server.resetHandlers(); readBody = null; saveBody = null; });
afterAll(() => server.close());

function readReturns(body: EmailPreferencesByLink | null, status = 200) {
  server.use(http.post(READ_URL, async ({ request }) => {
    readBody = await request.json();
    return body ? HttpResponse.json(body, { status }) : HttpResponse.json({ message: "bad" }, { status });
  }));
}

function saveReturns(status: number) {
  server.use(http.put(SAVE_URL, async ({ request }) => {
    saveBody = await request.json();
    return status === 204 ? new HttpResponse(null, { status }) : HttpResponse.json({ message: "x" }, { status });
  }));
}

function renderAt(entry: string) {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [marketingApi.reducerPath]: marketingApi.reducer },
    middleware: (gd) => gd().concat(marketingApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[entry]}>
        <Routes>
          <Route path="/email-preferences" element={<EmailPreferencesPage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe("EmailPreferencesPage", () => {
  it("reads the token from the fragment and posts it in the body", async () => {
    readReturns(ACTIVE);
    renderAt("/email-preferences#t=tok-123");

    expect(await screen.findByText("Ink Test")).toBeInTheDocument();
    expect(readBody).toEqual({ token: "tok-123" });
  });

  it("shows the studio's name and the three switches with their saved state", async () => {
    readReturns(ACTIVE);
    renderAt("/email-preferences#t=tok");

    expect(await screen.findByRole("switch", { name: "Automatic reminder emails" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getByRole("switch", { name: "Reminder emails from the studio" })).toHaveAttribute("aria-checked", "false");
    expect(screen.getByRole("switch", { name: "News and offers" })).toHaveAttribute("aria-checked", "true");
    expect(screen.getAllByRole("switch")).toHaveLength(3);
    expect(screen.getByText("Booking confirmations, changes, cancellations and receipts always come by email."))
      .toBeInTheDocument();
  });

  it("saves the switches with the token", async () => {
    readReturns(ACTIVE);
    saveReturns(204);
    const user = userEvent.setup();
    renderAt("/email-preferences#t=tok");

    await user.click(await screen.findByRole("switch", { name: "News and offers" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    expect(await screen.findByText("Your email preferences are saved.")).toBeInTheDocument();
    expect(saveBody).toEqual({
      token: "tok", automaticReminderEmails: true, studioReminderEmails: false, campaignEmails: false,
    });
    // The refetch after the save does not revert what was chosen.
    expect(screen.getByRole("switch", { name: "News and offers" })).toHaveAttribute("aria-checked", "false");
  });

  it("an expired link shows the studio's name and no switches", async () => {
    readReturns({
      status: "Expired", studioName: "Ink Test",
      automaticReminderEmails: null, studioReminderEmails: null, campaignEmails: null,
    });
    renderAt("/email-preferences#t=old");

    expect(await screen.findByText("This link has expired")).toBeInTheDocument();
    expect(screen.getByText("Use the link in a newer email from Ink Test.")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
  });

  it("a link that expires while the page is open says so on save", async () => {
    readReturns(ACTIVE);
    saveReturns(410);
    const user = userEvent.setup();
    renderAt("/email-preferences#t=tok");

    await user.click(await screen.findByRole("switch", { name: "News and offers" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    expect(await screen.findByText("This link has expired")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
  });

  it("a tampered link (400) says it isn't valid and shows no data", async () => {
    readReturns(null, 400);
    renderAt("/email-preferences#t=forged");

    expect(await screen.findByText("This link isn't valid")).toBeInTheDocument();
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
  });

  it("with no token in the link, asks for the whole link and calls nothing", async () => {
    renderAt("/email-preferences");

    expect(await screen.findByText("This link is incomplete")).toBeInTheDocument();
    expect(readBody).toBeNull();
  });

  it("a failed save says so", async () => {
    readReturns(ACTIVE);
    saveReturns(500);
    const user = userEvent.setup();
    renderAt("/email-preferences#t=tok");

    await user.click(await screen.findByRole("button", { name: /save preferences/i }));

    expect(await screen.findByText("Couldn't save. Try again.")).toBeInTheDocument();
  });
});

describe("readPreferenceTokenFromHash", () => {
  it("reads t= from the fragment", () => {
    expect(readPreferenceTokenFromHash("#t=abc.def")).toBe("abc.def");
    expect(readPreferenceTokenFromHash("t=abc")).toBe("abc");
  });

  it("is null when there is no token", () => {
    expect(readPreferenceTokenFromHash("")).toBeNull();
    expect(readPreferenceTokenFromHash("#t=")).toBeNull();
    expect(readPreferenceTokenFromHash("#x=1")).toBeNull();
  });
});
