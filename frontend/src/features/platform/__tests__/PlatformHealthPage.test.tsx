import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { appVersionApi } from "@/features/app-version";
import {
  GRAFANA_URL,
  HEALTH_EMPTY,
  PlatformHealthPage,
} from "@/features/platform/components/PlatformHealthPage";
import { formatClock } from "@/features/platform/healthFormat";
import type { PlatformHealthResponse } from "@/features/platform/platform.types";

// PB5: the admin Health page's states. Tiles say their state in words; the failures list sits under the jobs tile.
const ENDPOINT = "http://localhost/api/v1/platform/health";
const VERSION = "http://localhost/version.json";

const HEALTH: PlatformHealthResponse = {
  generatedAtUtc: "2026-12-10T13:05:00Z",
  sections: [
    { key: "core", title: "Core", state: "fail", reason: "Vault is sealed: every POK card payment fails until it is fixed.",
      figures: [{ label: "Vault", count: null, atUtc: null, text: "Degraded" }] },
    { key: "jobs", title: "Background jobs", state: "warn", reason: "1 job failed in the last 24 hours.",
      figures: [{ label: "Failed (24 h)", count: 1, atUtc: null, text: null }] },
    { key: "subscriptions", title: "Studio subscriptions", state: "ok", reason: "POK events are processed; no refund to pay.", figures: [] },
    { key: "deposits", title: "Client deposits", state: "ok", reason: "0 card deposits taken and 0 refunded in the last 24 hours.", figures: [] },
    { key: "webhooks", title: "Studio webhooks", state: "ok", reason: "No webhook deliveries in the last 24 hours.", figures: [] },
    { key: "messages", title: "Email and SMS", state: "ok", reason: "No failed email or SMS in the last 24 hours.", figures: [] },
  ],
  recentJobFailures: [{ jobType: "SendCampaignJob.RunAsync", failedAtUtc: "2026-12-10T12:00:00Z", exceptionType: "MySqlException" }],
  recurringJobs: [
    { id: "vault-health-check", lastRunState: "Succeeded", lastRunAtUtc: "2026-12-10T13:00:00Z", nextRunAtUtc: "2026-12-10T13:05:00Z", state: "ok", reason: null },
    { id: "pok-subscription-reconciliation", lastRunState: "Failed", lastRunAtUtc: "2026-12-10T12:41:00Z", nextRunAtUtc: "2026-12-10T13:41:00Z", state: "warn", reason: "Its last run failed." },
  ],
};

const server = setupServer(
  http.get(ENDPOINT, () => HttpResponse.json(HEALTH)),
  http.get(VERSION, () => HttpResponse.text('{"commit":"abcdef1234567890","build":"0123456789abcdef"}')),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: {
      auth:                        authReducer,
      [platformApi.reducerPath]:   platformApi.reducer,
      [appVersionApi.reducerPath]: appVersionApi.reducer,
    },
    middleware: (gd) => gd().concat(platformApi.middleware, appVersionApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/platform/health"]}>
        <PlatformHealthPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe("PlatformHealthPage", () => {
  it("shows a loading state first", () => {
    renderPage();
    expect(screen.getByLabelText("Loading health")).toBeInTheDocument();
  });

  it("shows one tile per section with its state in words, and when it was updated", async () => {
    renderPage();

    const core = await screen.findByRole("region", { name: "Core" });
    expect(within(core).getByText("Failing")).toBeInTheDocument();
    expect(within(core).getByText(/Vault is sealed/)).toBeInTheDocument();
    expect(within(core).getByText("Degraded")).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Background jobs" })).getByText("Needs a look")).toBeInTheDocument();
    expect(within(screen.getByRole("region", { name: "Email and SMS" })).getByText("OK")).toBeInTheDocument();
    expect(screen.getAllByRole("region")).toHaveLength(6);
    expect(screen.getByText(`Updated ${formatClock(HEALTH.generatedAtUtc)}`)).toBeInTheDocument();
  });

  it("lists the latest failures under the jobs tile: job, time and error type only", async () => {
    renderPage();

    const jobs = await screen.findByRole("region", { name: "Background jobs" });
    const list = within(jobs).getByRole("list", { name: "Latest job failures" });
    expect(within(list).getByText("SendCampaignJob.RunAsync")).toBeInTheDocument();
    expect(within(list).getByText("MySqlException")).toBeInTheDocument();
  });

  it("puts late or failed recurring jobs first, and opens the list when there are any", async () => {
    renderPage();

    const summary = await screen.findByText("Recurring jobs (2, 1 late or failed)");
    const details = summary.closest("details");
    expect(details).toHaveAttribute("open");
    const items = within(details as HTMLElement).getAllByRole("listitem");
    expect(items[0]).toHaveTextContent("pok-subscription-reconciliation");
    expect(items[0]).toHaveTextContent("Its last run failed.");
  });

  it("shows the live build from /version.json in the Core tile", async () => {
    renderPage();

    expect(await screen.findByText("abcdef12")).toBeInTheDocument();
    expect(screen.getByText("0123456789abcdef")).toBeInTheDocument();
  });

  it("links to Grafana", async () => {
    renderPage();

    const link = await screen.findByRole("link", { name: /Open Grafana/ });
    expect(link).toHaveAttribute("href", GRAFANA_URL);
  });

  it("names the error and offers Try again when the read fails", async () => {
    server.use(http.get(ENDPOINT, () => HttpResponse.json({ message: "boom" }, { status: 500 })));
    renderPage();

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Couldn't load this health summary");
    expect(within(alert).getByRole("button", { name: "Try again" })).toBeInTheDocument();
  });

  it("says so when no section came back", async () => {
    server.use(http.get(ENDPOINT, () => HttpResponse.json({ ...HEALTH, sections: [] })));
    renderPage();

    expect(await screen.findByText(HEALTH_EMPTY)).toBeInTheDocument();
  });
});
