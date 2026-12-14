import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { ConductReportInboxPage } from "@/features/conduct-reports/components/ConductReportInboxPage";
import type { ConductReportResponse } from "@/features/conduct-reports/conductReports.types";
import { MemoryRouter } from "react-router-dom";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const STANDARD_REPORT: ConductReportResponse = {
  id: "cr-1", studioId: "s1", studioName: "Ink Studio", artistId: "a1", artistName: "Maria Silva",
  appointmentId: "appt-1", appointmentDate: "2026-08-01T00:00:00.000Z",
  category: "PoorServiceQuality", isHighSeverity: false,
  reason: "The line work was sloppy.", attachmentUrls: [], attachmentCount: 0,
  status: "Open", resolutionNote: null, resolvedAt: null, createdAt: "2026-08-02T00:00:00.000Z",
  reporterUserId: "u-reporter", reporterName: "Jane Doe",
};

const HIGH_SEVERITY_REPORT: ConductReportResponse = {
  ...STANDARD_REPORT,
  id: "cr-2", category: "SexualMisconduct", isHighSeverity: true,
};

let lastUrl: URL | null = null;

const server = setupServer(
  http.get("http://localhost/api/v1/platform/conduct-reports", ({ request }) => {
    lastUrl = new URL(request.url);
    return HttpResponse.json([STANDARD_REPORT, HIGH_SEVERITY_REPORT]);
  }),
  http.patch("http://localhost/api/v1/conduct-reports/:id/status", () => new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [conductReportsApi.reducerPath]: conductReportsApi.reducer,
    },
    middleware: (gd) => gd().concat(conductReportsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "admin@test.com" }, token: "fake", tenantId: null, role: "admin" } as any,
    },
  });
}

function renderPage() {
  render(
    <Provider store={makeStore()}>
      {/* The receipt links the audit log, so the page needs a router, as it always has in the app. */}
      <MemoryRouter>
        <ConductReportInboxPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe("ConductReportInboxPage", () => {
  it("status controls are enabled regardless of severity", async () => {
    const user = userEvent.setup();
    renderPage();

    const standardToggle = await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    await user.click(standardToggle);
    expect(within(standardToggle.parentElement!).getByRole("button", { name: /^resolved$/i })).not.toBeDisabled();

    const highToggle = screen.getByRole("button", { name: /sexual misconduct/i, expanded: false });
    await user.click(highToggle);
    expect(within(highToggle.parentElement!).getByRole("button", { name: /^resolved$/i })).not.toBeDisabled();
  });

  it("clicking a status button calls updateConductReportStatus", async () => {
    const user = userEvent.setup();
    let captured: unknown = null;
    server.use(
      http.patch("http://localhost/api/v1/conduct-reports/:id/status", async ({ request }) => {
        captured = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderPage();

    const toggle = await screen.findByRole("button", { name: /sexual misconduct/i, expanded: false });
    await user.click(toggle);
    await user.click(within(toggle.parentElement!).getByRole("button", { name: /^resolved$/i }));

    await waitFor(() => expect(captured).toMatchObject({ status: "Resolved" }));
  });

  it("status filter narrows the list via the RTK Query params", async () => {
    const user = userEvent.setup();
    renderPage();
    // A row-only text: "Poor service quality" is also a filter chip, so it is there before the list.
    await screen.findAllByText(/reported by jane doe/i);

    await user.click(screen.getByRole("button", { name: /^resolved$/i }));

    await waitFor(() => expect(lastUrl?.searchParams.get("status")).toBe("Resolved"));
  });

  it("category filter narrows the list via the RTK Query params", async () => {
    const user = userEvent.setup();
    renderPage();
    // Wait on text only a report row renders. "Poor service quality" is also a filter chip, so
    // waiting on it resolved at once, before the list; this test then passed only while the list
    // was still missing, and failed whenever it had arrived (the chip and the matching row both
    // matched the old regex). Reproduced 2026-11-06 by pausing 300 ms before the click.
    await screen.findAllByText(/reported by jane doe/i);

    // Exact name: only the chip's accessible name is exactly the label; a row's name also holds
    // the reporter and date.
    await user.click(screen.getByRole("button", { name: "Sexual misconduct or abuse" }));

    await waitFor(() => expect(lastUrl?.searchParams.get("category")).toBe("SexualMisconduct"));
  });

  it("shows the reporter identity for the admin", async () => {
    renderPage();

    const matches = await screen.findAllByText(/reported by jane doe/i);
    expect(matches.length).toBeGreaterThan(0);
  });
});

describe("A11Y3: the reporter's attachments", () => {
  const SHOT_1 = "https://cdn.example.com/conduct-reports/shot-1.png";
  const SHOT_2 = "https://cdn.example.com/conduct-reports/shot-2.jpg";

  it("an opened report shows each attachment as a thumbnail that opens the full image", async () => {
    server.use(http.get("http://localhost/api/v1/platform/conduct-reports", () =>
      HttpResponse.json([{ ...STANDARD_REPORT, attachmentUrls: [SHOT_1, SHOT_2] }])));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    const list = screen.getByRole("list", { name: "Attachments" });
    const images = within(list).getAllByRole("img");
    expect(images).toHaveLength(2);
    expect(images[0]).toHaveAttribute("src", SHOT_1);
    expect(images[0]).toHaveAccessibleName("Report attachment 1 of 2");
    expect(images[1]).toHaveAttribute("src", SHOT_2);
    const links = within(list).getAllByRole("link");
    expect(links.map((a) => a.getAttribute("href"))).toEqual([SHOT_1, SHOT_2]);
    for (const link of links) {
      expect(link).toHaveAttribute("target", "_blank");
      expect(link).toHaveAttribute("rel", "noopener noreferrer");
    }
  });

  it("a report with no attachments shows no attachment list", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    expect(screen.getByText("The line work was sloppy.")).toBeInTheDocument();
    expect(screen.queryByRole("list", { name: "Attachments" })).not.toBeInTheDocument();
  });

  it("the attachments stay hidden until the report is opened", async () => {
    server.use(http.get("http://localhost/api/v1/platform/conduct-reports", () =>
      HttpResponse.json([{ ...STANDARD_REPORT, attachmentUrls: [SHOT_1] }])));
    renderPage();

    await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    expect(screen.queryByRole("list", { name: "Attachments" })).not.toBeInTheDocument();
  });
});

describe("D04: receipts and the server's reason", () => {
  it("a status change leaves a page-level receipt linking the audit log", async () => {
    const user = userEvent.setup();
    renderPage();
    const toggle = await screen.findByRole("button", { name: /sexual misconduct/i, expanded: false });
    await user.click(toggle);
    await user.click(within(toggle.parentElement!).getByRole("button", { name: /^resolved$/i }));
    const receipt = (await screen.findByText("The conduct report filed at Ink Studio is now Resolved.")).closest("[role='status']") as HTMLElement;
    expect(within(receipt).getByRole("link", { name: /view in the audit log/i }))
      .toHaveAttribute("href", "/platform/audit-log?studioId=s1&action=ConductReport.StatusUpdated");
  });

  it("a failed status change shows the server's reason", async () => {
    const { toast } = await import("sonner");
    server.use(http.patch("http://localhost/api/v1/conduct-reports/:id/status", () =>
      HttpResponse.json({ message: "This report is already closed." }, { status: 422 })));
    const user = userEvent.setup();
    renderPage();
    const toggle = await screen.findByRole("button", { name: /sexual misconduct/i, expanded: false });
    await user.click(toggle);
    await user.click(within(toggle.parentElement!).getByRole("button", { name: /^resolved$/i }));
    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("This report is already closed."));
  });
});
