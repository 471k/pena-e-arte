import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { ConductReportsPage } from "@/features/conduct-reports/components/ConductReportsPage";
import type { ConductReportResponse } from "@/features/conduct-reports/conductReports.types";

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
  reporterUserId: "u-reporter-2", reporterName: "Jane Doe 2",
};

const server = setupServer(
  http.get("http://localhost/api/v1/studios/me/conduct-reports", () =>
    HttpResponse.json([STANDARD_REPORT, HIGH_SEVERITY_REPORT])),
  http.get("http://localhost/api/v1/artists/me/conduct-reports", () =>
    // Backend redaction always nulls these for the artist read — simulate a hypothetical
    // payload leak here on purpose, to prove the frontend ALSO never renders it even if the
    // API response were somehow wrong (belt-and-suspenders on top of the backend test).
    HttpResponse.json([{ ...STANDARD_REPORT, reporterUserId: "leaked-id", reporterName: "Leaked Name" }])),
  http.patch("http://localhost/api/v1/conduct-reports/:id/status", () => new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function makeStore(role: "owner" | "artist") {
  return configureStore({
    reducer: {
      auth: authReducer,
      [conductReportsApi.reducerPath]: conductReportsApi.reducer,
    },
    middleware: (gd) => gd().concat(conductReportsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: `${role}@test.com` }, token: "fake", tenantId: "t1", role } as any,
    },
  });
}

function renderPage(role: "owner" | "artist", initialPath = "/conduct-reports") {
  render(
    <Provider store={makeStore(role)}>
      <MemoryRouter initialEntries={[initialPath]}>
        <ConductReportsPage />
      </MemoryRouter>
    </Provider>,
  );
}

describe("ConductReportsPage — owner view", () => {
  it("shows working status buttons for a Standard-severity report", async () => {
    const user = userEvent.setup();
    renderPage("owner");

    const toggle = await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);

    expect(card.getByRole("button", { name: /^resolved$/i })).toBeInTheDocument();
    expect(card.queryByText(/only tattooos staff can close/i)).not.toBeInTheDocument();
  });

  it("shows locked/escalated copy instead of status buttons for a High-severity report", async () => {
    const user = userEvent.setup();
    renderPage("owner");

    const toggle = await screen.findByRole("button", { name: /sexual misconduct/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);

    expect(card.getByText(/only tattooos staff can close this report/i)).toBeInTheDocument();
    expect(card.queryByRole("button", { name: /^resolved$/i })).not.toBeInTheDocument();
  });

  it("shows the reporter's real name for the owner", async () => {
    const user = userEvent.setup();
    renderPage("owner");

    const toggle = await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);

    // Scoped to this specific card — the second (High-severity) card's "Jane Doe 2" would
    // otherwise also match an unanchored /reported by jane doe/i on the page as a whole.
    expect(card.getByText(/reported by jane doe$/i)).toBeInTheDocument();
  });
});

describe("ConductReportsPage — artist view", () => {
  it("never renders reporter identity, even when the API payload includes it", async () => {
    renderPage("artist");

    await screen.findByText(/poor service quality/i);

    expect(screen.queryByText(/leaked name/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/leaked-id/i)).not.toBeInTheDocument();
    expect(screen.getByText(/reported by anonymous/i)).toBeInTheDocument();
  });

  it("shows no status-change controls for the artist", async () => {
    const user = userEvent.setup();
    renderPage("artist");

    const toggle = await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);

    expect(card.queryByRole("button", { name: /^resolved$/i })).not.toBeInTheDocument();
    expect(card.queryByRole("button", { name: /^dismissed$/i })).not.toBeInTheDocument();
  });
});

describe("HLP (RUN6) + ATT1 (RUN7): the reporter's attachments on the owner page; only a count for the artist", () => {
  const SHOT_1 = "https://cdn.example.com/conduct-reports/shot-1.png";
  const SHOT_2 = "https://cdn.example.com/conduct-reports/shot-2.jpg";

  async function openAndReadAttachments(role: "owner" | "artist") {
    const user = userEvent.setup();
    renderPage(role);
    const toggle = await screen.findByRole("button", { name: /poor service quality/i, expanded: false });
    expect(screen.queryByRole("list", { name: "Attachments" })).not.toBeInTheDocument();
    await user.click(toggle);
    return screen.getByRole("list", { name: "Attachments" });
  }

  function expectThumbnails(list: HTMLElement) {
    const images = within(list).getAllByRole("img");
    expect(images.map((img) => img.getAttribute("src"))).toEqual([SHOT_1, SHOT_2]);
    expect(images[0]).toHaveAccessibleName("Report attachment 1 of 2");
    const links = within(list).getAllByRole("link");
    expect(links.map((a) => a.getAttribute("href"))).toEqual([SHOT_1, SHOT_2]);
    for (const link of links) {
      expect(link).toHaveAttribute("target", "_blank");
      expect(link).toHaveAttribute("rel", "noopener noreferrer");
    }
  }

  it("the owner's opened report shows each attachment as a thumbnail that opens the full image", async () => {
    server.use(http.get("http://localhost/api/v1/studios/me/conduct-reports", () =>
      HttpResponse.json([{ ...STANDARD_REPORT, attachmentUrls: [SHOT_1, SHOT_2], attachmentCount: 2 }])));
    expectThumbnails(await openAndReadAttachments("owner"));
  });

  // ATT1: the server sends the artist no URLs, only the count. The card says files exist and who can see them.
  it("the artist's opened report says how many files the client attached, with no thumbnails and no reporter identity", async () => {
    const user = userEvent.setup();
    server.use(http.get("http://localhost/api/v1/artists/me/conduct-reports", () =>
      HttpResponse.json([{ ...STANDARD_REPORT, attachmentUrls: [], attachmentCount: 2, reporterUserId: null, reporterName: null }])));
    renderPage("artist");
    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    expect(screen.getByText(
      "The client attached 2 files. Only your studio owner and TattooOS staff can see them.")).toBeInTheDocument();
    expect(screen.queryByRole("list", { name: "Attachments" })).not.toBeInTheDocument();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
    expect(screen.queryByText(/jane doe/i)).not.toBeInTheDocument();
  });

  it("the artist's card never renders a thumbnail, even if a response wrongly carried URLs", async () => {
    const user = userEvent.setup();
    server.use(http.get("http://localhost/api/v1/artists/me/conduct-reports", () =>
      HttpResponse.json([{ ...STANDARD_REPORT, attachmentUrls: [SHOT_1], attachmentCount: 1, reporterUserId: null, reporterName: null }])));
    renderPage("artist");
    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    expect(screen.getByText(
      "The client attached 1 file. Only your studio owner and TattooOS staff can see them.")).toBeInTheDocument();
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
    expect(screen.queryByRole("link")).not.toBeInTheDocument();
  });

  it("the artist's report with no attachments says nothing about files", async () => {
    const user = userEvent.setup();
    renderPage("artist");
    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    expect(screen.getByText("The line work was sloppy.")).toBeInTheDocument();
    expect(screen.queryByText(/the client attached/i)).not.toBeInTheDocument();
  });

  it("a report with no attachments shows no attachment list", async () => {
    const user = userEvent.setup();
    renderPage("owner");
    await user.click(await screen.findByRole("button", { name: /poor service quality/i, expanded: false }));

    expect(screen.getByText("The line work was sloppy.")).toBeInTheDocument();
    expect(screen.queryByRole("list", { name: "Attachments" })).not.toBeInTheDocument();
  });
});

describe("ConductReportsPage — owner viewing via their own artist-mode nav", () => {
  it("renders the artist (redacted, no controls) view when ?artistId= is present", async () => {
    renderPage("owner", "/conduct-reports?artistId=my-own-artist-id");

    await screen.findByText(/poor service quality/i);

    expect(screen.getByText("Reports About Me")).toBeInTheDocument();
    expect(screen.queryByText(/leaked name/i)).not.toBeInTheDocument();
    expect(screen.getByText(/reported by anonymous/i)).toBeInTheDocument();
  });

  it("still renders the full owner (studio-wide) view when ?artistId= is absent", async () => {
    renderPage("owner", "/conduct-reports");

    await screen.findByText(/poor service quality/i);

    // OWNER-DASHBOARD 2.10: the owner's page is "Client conduct" (the artist's stays "Reports About Me").
    expect(screen.getByText("Client conduct")).toBeInTheDocument();
    expect(screen.getByText(/reported by jane doe$/i)).toBeInTheDocument();
  });
});
