import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";
import { MemoryRouter, useLocation } from "react-router-dom";

import authReducer from "@/features/auth/authSlice";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { FeedbackInboxPage } from "@/features/feedback/components/FeedbackInboxPage";
import type { FeedbackReportResponse } from "@/features/feedback/feedback.types";
import { formatDay } from "@/features/feedback/requestLabels";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

/** What a report without anything special has. */
const PLAIN = {
  guestEmail: null, category: "Other", source: "Form", routedTo: "PlatformAdmin", aboutStudioOwner: false, assignedToUserId: null,
  hasChat: false, chatReadAt: [],
} satisfies Partial<FeedbackReportResponse>;
const ADMINS = [{ id: "u1", name: "Admin One" }, { id: "u2", name: "Admin Two" }];

const REPORTS: FeedbackReportResponse[] = [
  {
    ...PLAIN, id: "fb-1", type: "BugReport", title: "Broken button", body: "The submit button does nothing on Safari.",
    status: "Open", studioName: "Studio A", submitterRole: "artist",
    adminNote: null, createdAt: "2026-07-01T00:00:00.000Z", resolvedAt: null,
  },
  {
    ...PLAIN, id: "fb-3", type: "SupportRequest", title: "Cannot export clients", body: "Export gives an empty file.",
    status: "Reviewing", studioName: "Studio C", submitterRole: "owner",
    adminNote: null, createdAt: "2026-06-20T00:00:00.000Z", resolvedAt: null,
  },
  {
    ...PLAIN, id: "fb-4", type: "SupportRequest", title: "Login loop fixed", body: "Was looping, now fine.",
    status: "Resolved", studioName: "Studio D", submitterRole: "artist",
    adminNote: null, createdAt: "2026-06-25T00:00:00.000Z", resolvedAt: "2026-06-26T00:00:00.000Z",
  },
  {
    ...PLAIN, id: "fb-2", type: "FeatureRequest", title: "Add dark mode", body: "It would be great to have a dark theme.",
    status: "Resolved", studioName: "Studio B", submitterRole: "owner",
    adminNote: "Shipped in v2", createdAt: "2026-06-28T00:00:00.000Z", resolvedAt: "2026-06-29T00:00:00.000Z",
  },
];

let lastUrl: URL | null = null;

const server = setupServer(
  http.get("http://localhost/api/v1/platform/feedback", ({ request }) => {
    lastUrl = new URL(request.url);
    return HttpResponse.json(REPORTS);
  }),
  http.patch("http://localhost/api/v1/platform/feedback/:id/status", ({ params }) =>
    HttpResponse.json({ ...REPORTS[0], id: params.id as string, status: "Reviewing" }),
  ),
  http.get("http://localhost/api/v1/feedback/:id/messages", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/platform/feedback/assignees", () => HttpResponse.json(ADMINS)),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      auth:                      authReducer,
      [feedbackApi.reducerPath]: feedbackApi.reducer,
    },
    middleware: (gd) => gd().concat(feedbackApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "admin@test.com" }, token: "fake", tenantId: null, role: "admin" } as any,
    },
  });
}

function SearchProbe() {
  return <output data-testid="location-search">{useLocation().search}</output>;
}

function renderPage(path = "/platform/feedback") {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[path]}>
        <FeedbackInboxPage />
        <SearchProbe />
      </MemoryRouter>
    </Provider>,
  );
}

describe("FeedbackInboxPage", () => {
  it("renders loading skeletons while isLoading", () => {
    server.use(
      http.get("http://localhost/api/v1/platform/feedback", async () => {
        await new Promise((r) => setTimeout(r, 50));
        return HttpResponse.json(REPORTS);
      }),
    );
    renderPage();

    expect(document.querySelectorAll(".animate-pulse").length).toBeGreaterThan(0);
  });

  it("opens on support triage: support requests and bug reports that need action, oldest first", async () => {
    renderPage();

    expect(await screen.findByText("Broken button")).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: "Support triage" })).toHaveAttribute("aria-selected", "true");
    expect(screen.getByRole("button", { name: "Needs action" })).toHaveAttribute("aria-pressed", "true");
    // Product feedback isn't mixed in, and a resolved support request doesn't need action.
    expect(screen.queryByText("Add dark mode")).not.toBeInTheDocument();
    expect(screen.queryByText("Login loop fixed")).not.toBeInTheDocument();
    // The Reviewing request from 20 June comes before the Open bug from 1 July.
    const titles = screen.getAllByRole("button", { expanded: false }).map((b) => b.textContent ?? "");
    expect(titles.findIndex((t) => t.includes("Cannot export clients")))
      .toBeLessThan(titles.findIndex((t) => t.includes("Broken button")));
  });

  it("a support request's card carries the reference its email names; a bug report's card doesn't", async () => {
    server.use(http.get("http://localhost/api/v1/platform/feedback", () => HttpResponse.json([
      { ...REPORTS[1], id: "1a2b3c4d-0000-0000-0000-000000000000" },
      { ...REPORTS[0], id: "9f8e7d6c-0000-0000-0000-000000000000" },
    ])));
    renderPage();

    expect(await screen.findByText(/Studio C · owner · .* · SR-1A2B3C4D/)).toBeInTheDocument();
    expect(screen.getByText(/Studio A · artist/)).not.toHaveTextContent("SR-");
  });

  it("product feedback is its own view, newest first, with every status, and the view is in the URL", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    await user.click(screen.getByRole("tab", { name: "Product feedback" }));

    expect(await screen.findByText("Add dark mode")).toBeInTheDocument();
    expect(screen.queryByText("Broken button")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Needs action" })).not.toBeInTheDocument();
    expect(screen.getByTestId("location-search")).toHaveTextContent("?view=feedback");
  });

  it("a resolved support request is one click away in triage, under its status", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    await user.click(screen.getByRole("button", { name: /^resolved$/i }));

    expect(await screen.findByText("Login loop fixed")).toBeInTheDocument();
  });

  it("shows the Bug Report badge for a BugReport entry", async () => {
    renderPage();

    expect(await screen.findByText("Bug Report")).toBeInTheDocument();
  });

  it("shows the correct status badge per entry", async () => {
    renderPage("/platform/feedback?view=feedback&status=all");

    // Scoped to <span> — the status *filter chip* bar also renders a "Resolved"
    // button, so an unscoped query is ambiguous once both are on screen.
    expect(await screen.findByText("Resolved", { selector: "span" })).toBeInTheDocument();
  });

  it("filtering by type chip updates the RTK Query params", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    await user.click(screen.getByRole("button", { name: /^bug report$/i }));

    await waitFor(() => expect(lastUrl?.searchParams.get("type")).toBe("BugReport"));
  });

  it("filtering by status chip updates the RTK Query params", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    await user.click(screen.getByRole("button", { name: /^resolved$/i }));

    await waitFor(() => expect(lastUrl?.searchParams.get("status")).toBe("Resolved"));
  });

  it("expanding a card shows the full body, note textarea, and status buttons", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    const toggle = screen.getByRole("button", { name: /broken button/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);

    expect(card.getByText("The submit button does nothing on Safari.")).toBeInTheDocument();
    expect(card.getByLabelText(/admin note/i)).toBeInTheDocument();
    expect(card.getByRole("button", { name: /^dismissed$/i })).toBeInTheDocument();
  });

  it("clicking a status button calls updateFeedbackStatus", async () => {
    const user = userEvent.setup();
    let captured: unknown = null;
    server.use(
      http.patch("http://localhost/api/v1/platform/feedback/:id/status", async ({ request, params }) => {
        captured = await request.json();
        return HttpResponse.json({ ...REPORTS[0], id: params.id as string, status: "Reviewing" });
      }),
    );
    renderPage();
    await screen.findByText("Broken button");

    const toggle = screen.getByRole("button", { name: /broken button/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);
    await user.click(card.getByRole("button", { name: /^reviewing$/i }));

    await waitFor(() => expect(captured).toMatchObject({ status: "Reviewing" }));
  });

  it("a status update leaves a receipt linking the audit log, without the internal note's text", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Broken button");

    const toggle = screen.getByRole("button", { name: /broken button/i, expanded: false });
    await user.click(toggle);
    const card = within(toggle.parentElement!);
    await user.click(card.getByRole("button", { name: /^reviewing$/i }));

    const receipt = (await screen.findByText(/is now Reviewing/)).closest("[role='status']") as HTMLElement;
    expect(within(receipt).getByRole("link", { name: /view in the audit log/i }))
      .toHaveAttribute("href", "/platform/audit-log?action=Feedback.StatusUpdated");
    expect(toast.success).not.toHaveBeenCalled();
  });

  describe("SUPPORT-ASSISTANT 17.2: who reads a request, who takes care of it, and the chat behind it", () => {
    const chat = { ...REPORTS[1], source: "Assistant", hasChat: true } satisfies FeedbackReportResponse;
    const list = (...reports: FeedbackReportResponse[]) =>
      server.use(http.get("http://localhost/api/v1/platform/feedback", ({ request }) => {
        lastUrl = new URL(request.url);
        return HttpResponse.json(reports);
      }));
    const open = async (user: ReturnType<typeof userEvent.setup>, name: RegExp) => {
      const toggle = await screen.findByRole("button", { name, expanded: false });
      await user.click(toggle);
      return within(toggle.parentElement!);
    };

    it("starts with what the TattooOS team reads, and the three lists narrow it down", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByText("Broken button");
      expect(lastUrl?.searchParams.get("reader")).toBe("PlatformAdmin");
      expect(screen.getByLabelText("Read by")).toHaveValue("PlatformAdmin");

      await user.selectOptions(screen.getByLabelText("Read by"), "Anyone");
      await waitFor(() => expect(lastUrl?.searchParams.has("reader")).toBe(false));
      await user.selectOptions(screen.getByLabelText("Sent with"), "Visitor");
      await waitFor(() => expect(lastUrl?.searchParams.get("source")).toBe("Guest"));
      await user.selectOptions(screen.getByLabelText("Assigned to"), "Me (Admin One)");
      await waitFor(() => expect(lastUrl?.searchParams.get("assignee")).toBe("u1"));
      await user.selectOptions(screen.getByLabelText("Assigned to"), "Nobody");
      await waitFor(() => expect(lastUrl?.searchParams.get("assignee")).toBe("none"));
      expect(screen.getByTestId("location-search")).toHaveTextContent("?reader=any&source=Guest&assignee=none");
    });

    it("with nothing under the lists it says so, not that everything is done", async () => {
      list();
      renderPage("/platform/feedback?source=Guest");
      expect(await screen.findByText("Nothing matches these filters.")).toBeInTheDocument();
    });

    it("product feedback has no such lists and asks for everything", async () => {
      renderPage("/platform/feedback?view=feedback&source=Guest&assignee=u1");
      await screen.findByText("Add dark mode");
      expect(screen.queryByLabelText("Read by")).not.toBeInTheDocument();
      expect([...lastUrl!.searchParams.keys()]).toEqual([]);
    });

    it("a visitor's request shows the address each reply goes to", async () => {
      const user = userEvent.setup();
      list({ ...REPORTS[1], source: "Guest", guestEmail: "visitor@example.com", category: "Account" });
      renderPage();
      const card = await open(user, /cannot export clients/i);
      expect(card.getByText("visitor@example.com")).toBeInTheDocument();
      expect(card.getByText(/no account, so each reply you send goes to this email address/i)).toBeInTheDocument();
      expect(card.getByText("Their account or signing in")).toBeInTheDocument();
    });

    it("a visitor has no studio: the card names none, and the receipt names the request", async () => {
      const user = userEvent.setup();
      list({ ...REPORTS[1], id: "3a2b3c4d-0000-4000-8000-000000000000", source: "Guest", guestEmail: "visitor@example.com", studioName: "TattooOS", submitterRole: "visitor" });
      renderPage();
      const card = await open(user, /cannot export clients/i);
      expect(card.getByText(`visitor · ${formatDay(REPORTS[1].createdAt)} · SR-3A2B3C4D`)).toBeInTheDocument();
      await user.click(card.getByRole("button", { name: "Resolved" }));
      expect(await screen.findByText(/^SR-3A2B3C4D is now Resolved\.$/)).toBeInTheDocument();
    });

    it("assigning sends the admin's id and leaves a receipt without a name", async () => {
      const user = userEvent.setup();
      const sent: unknown[] = [];
      server.use(http.patch("http://localhost/api/v1/platform/feedback/fb-3/assignee", async ({ request }) => {
        sent.push(await request.json());
        return new HttpResponse(null, { status: 204 });
      }));
      renderPage();
      const card = await open(user, /cannot export clients/i);
      await waitFor(() => expect(card.getByRole("option", { name: "Admin Two" })).toBeInTheDocument());
      await user.selectOptions(card.getByLabelText("Assigned to"), "Admin Two");

      const receipt = (await screen.findByText(/is assigned\.$/)).closest("[role='status']") as HTMLElement;
      expect(sent).toEqual([{ userId: "u2" }]);
      expect(receipt).not.toHaveTextContent("Admin Two");
      expect(within(receipt).getByRole("link", { name: /view in the audit log/i })).toHaveAttribute("href", "/platform/audit-log?action=Feedback.Assigned");
    });

    it("shows a chat's figures without a word of it, and its text only for a reason", async () => {
      const user = userEvent.setup();
      const reasons: unknown[] = [];
      list(chat);
      server.use(
        http.get("http://localhost/api/v1/platform/feedback/fb-3/chat", () => HttpResponse.json({
          startedAt: "2026-06-20T09:00:00Z", deletedAt: "2026-06-27T09:00:00Z",
          answers: [{ askedAt: "2026-06-20T09:01:00Z", outcome: "no-answer", articles: ["owner-reports"], inputTokens: 3100, outputTokens: 40, latencyMs: 1840, helpful: null }],
        })),
        http.post("http://localhost/api/v1/platform/feedback/fb-3/chat/read", async ({ request }) => {
          reasons.push(await request.json());
          return HttpResponse.json({ lines: [
            { at: "2026-06-20T09:01:00Z", fromPerson: true, text: "why is my export empty" },
            { at: "2026-06-20T09:01:02Z", fromPerson: false, text: "I'm not sure about that one." },
          ] });
        }),
      );
      renderPage();
      const card = await open(user, /cannot export clients/i);
      expect(await card.findByText("owner-reports")).toBeInTheDocument();
      expect(card.getByText("No answer")).toBeInTheDocument();
      expect(card.getByText("3100 / 40")).toBeInTheDocument();
      expect(card.getByText("1.8 s")).toBeInTheDocument();
      expect(screen.queryByText("why is my export empty")).not.toBeInTheDocument();

      await user.click(card.getByRole("button", { name: "Read the chat" }));
      const dialog = within(await screen.findByRole("dialog", { name: "Read this chat?" }));
      await user.type(dialog.getByLabelText("Why do you need to read it?"), "because");
      await user.click(dialog.getByRole("button", { name: "Read the chat" }));
      expect(await dialog.findByText("Say why in at least 10 characters.")).toBeInTheDocument();
      expect(reasons).toEqual([]);

      await user.type(dialog.getByLabelText("Why do you need to read it?"), " they asked me to");
      await user.click(dialog.getByRole("button", { name: "Read the chat" }));
      expect(await screen.findByText("why is my export empty")).toBeInTheDocument();
      expect(reasons).toEqual([{ reason: "because they asked me to" }]);
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    });

    it("says when the chat is gone, and asks for nothing where there was none", async () => {
      const user = userEvent.setup();
      list(chat);
      server.use(http.get("http://localhost/api/v1/platform/feedback/fb-3/chat", () => HttpResponse.json({ title: "Not found" }, { status: 404 })));
      renderPage();
      const card = await open(user, /cannot export clients/i);
      expect(await card.findByText(/chats are deleted after 7 days, so it may be gone/i)).toBeInTheDocument();
      expect(card.queryByRole("button", { name: "Read the chat" })).not.toBeInTheDocument();
    });
  });

  it("shows an empty state when there is no feedback", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/feedback", () => HttpResponse.json([])),
    );
    renderPage();

    expect(await screen.findByText(/nothing needs action/i)).toBeInTheDocument();
  });

  it("shows an error state with a retry button", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/feedback", () => HttpResponse.json({ message: "fail" }, { status: 500 })),
    );
    renderPage();

    expect(await screen.findByText(/failed to load feedback/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /retry/i })).toBeInTheDocument();
  });
});
