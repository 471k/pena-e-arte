import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "../platformApi";
import type { PolicyNoticeProgress } from "../platform.types";
import { PolicyNoticesPage } from "../components/PolicyNoticesPage";

const PROGRESS = "http://localhost/api/v1/platform/policy-notices";
const OFF: PolicyNoticeProgress = {
  key: "privacy-meta-2027-01", effectiveDate: null, emailDeadlineUtc: null, emailsEnabled: false, openAccounts: 41, sent: 0, waiting: 0,
  failed: 0, notNeeded: 0, dismissed: 0, firstSentAt: null, lastSentAt: null, maxEmailsPerDay: 40, earliestEffectiveDate: "2027-01-07", state: "Off",
};
const ON: PolicyNoticeProgress = {
  ...OFF, effectiveDate: "2027-01-20", emailDeadlineUtc: "2027-01-12T23:00:00Z", emailsEnabled: true, sent: 30, waiting: 10, failed: 1,
  notNeeded: 2, dismissed: 7, firstSentAt: "2026-12-28T10:08:00Z", lastSentAt: "2026-12-28T23:18:00Z", state: "Sending",
};
let progress: PolicyNoticeProgress = OFF;

const server = setupServer(http.get(PROGRESS, () => HttpResponse.json(progress)));
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { progress = OFF; });
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u4", email: "admin@platform.test" }, token: "fake", tenantId: null, role: "admin" } as any,
    },
  });
  render(<Provider store={store}><MemoryRouter><PolicyNoticesPage /></MemoryRouter></Provider>);
  return userEvent.setup();
}
/** What stands beside this label. */
const fact = async (label: string): Promise<string | null> => (await screen.findByText(label)).nextElementSibling!.textContent;

describe("PolicyNoticesPage", () => {
  it.each<[PolicyNoticeProgress, role: "status" | "alert", string]>([
    [OFF, "status", "Not switched on. If the first emails go out tomorrow, the policy can change on 7 January 2027 at the earliest."],
    [{ ...ON, sent: 0, waiting: 41, failed: 0, state: "TooLate" }, "alert",
      "The date is too early for 41 accounts at 40 a day. Nothing was sent. Earliest date: 7 January 2027."],
    [ON, "status", "30 of 41 sent."],
    [{ ...ON, sent: 41, waiting: 0, failed: 0, state: "AllSent" }, "status", "Everyone has the email. The policy can change on 20 January 2027."],
    [{ ...ON, state: "Incomplete" }, "alert", "11 accounts didn't get the email before the deadline."],
    [{ ...ON, sent: 40, waiting: 0, failed: 1, state: "Incomplete" }, "alert", "1 account didn't get the email before the deadline."],
  ])("$state: says where the notice stands", async (answer, role, words) => {
    progress = answer;
    renderPage();
    expect(await screen.findByRole(role)).toHaveTextContent(words);
  });

  it("shows the counts and the dates, by the clock in Tirana", async () => {
    progress = ON;
    renderPage();
    expect(await fact("Accounts that can sign in")).toBe("41");
    expect(await fact("Emails sent")).toBe("30");
    expect(await fact("Waiting")).toBe("10");
    expect(await fact("Failed")).toBe("1");
    expect(await fact("No email needed")).toBe("2");
    expect(await fact("Closed the notice in the app")).toBe("7");
    expect(await fact("The policy changes on")).toBe("20 January 2027");
    expect(await fact("Emails go out until")).toMatch(/^13 January 2027.*00:00$/);
    expect(await fact("Emails are switched")).toBe("On");
    expect(await fact("First email")).toMatch(/^28 December 2026.*11:08$/);
    expect(await fact("Last email")).toMatch(/^29 December 2026.*00:18$/);
    expect(await fact("Emails a day, at most")).toBe("40");
  });

  it("switched off, there are no dates yet", async () => {
    renderPage();
    expect(await fact("The policy changes on")).toBe("No date yet");
    expect(await fact("Emails go out until")).toBe("No date yet");
    expect(await fact("Emails are switched")).toBe("Off");
    expect(await fact("First email")).toBe("Not yet");
  });

  it("while it loads there is no figure yet", () => {
    server.use(http.get(PROGRESS, () => new Promise<never>(() => {})));
    renderPage();
    expect(document.querySelector("[aria-busy='true']")).toBeInTheDocument();
    expect(screen.queryByRole("definition")).not.toBeInTheDocument();
  });

  it("a failed load says so, and Try again asks again", async () => {
    server.use(http.get(PROGRESS, () => new HttpResponse(null, { status: 500 }), { once: true }));
    const user = renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent("The figures didn't load.");
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByRole("status")).toHaveTextContent("Not switched on.");
  });

  it("has nothing to click but the reload", async () => {
    renderPage();
    await screen.findByRole("status");
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });
});
