import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { feedbackApi } from "../feedbackApi";
import { SupportTicketThread } from "../components/SupportTicketThread";
import type { MyFeedbackReportResponse, FeedbackMessageResponse } from "../feedback.types";

const REPORT: MyFeedbackReportResponse = {
  id: "fb-1", type: "SupportRequest", title: "Billing question", body: "Where do I see my invoices?",
  status: "Open", studioName: "Ink Soul", submitterRole: "owner",
  createdAt: "2026-07-21T00:00:00.000Z", resolvedAt: null,
};

const MESSAGES: FeedbackMessageResponse[] = [
  {
    id: "msg-1", feedbackReportId: "fb-1", authorUserId: "u1", authorRole: "owner",
    body: "Any update?", createdAt: "2026-07-21T01:00:00.000Z",
  },
  {
    id: "msg-2", feedbackReportId: "fb-1", authorUserId: "u9", authorRole: "admin",
    body: "Looking into it now.", createdAt: "2026-07-21T02:00:00.000Z",
  },
];

const server = setupServer(
  http.get("http://localhost/api/v1/feedback/fb-1/messages", () => HttpResponse.json(MESSAGES)),
  http.post("http://localhost/api/v1/feedback/fb-1/messages", async ({ request }) => {
    const body = await request.json() as { body: string };
    return HttpResponse.json({
      id: "msg-3", feedbackReportId: "fb-1", authorUserId: "u1", authorRole: "owner",
      body: body.body, createdAt: "2026-07-21T03:00:00.000Z",
    });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function renderThread(canReply = true, report: MyFeedbackReportResponse = REPORT) {
  const store = configureStore({
    reducer: { auth: authReducer, [feedbackApi.reducerPath]: feedbackApi.reducer },
    middleware: (gd) => gd().concat(feedbackApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@test.com" }, token: "fake", tenantId: "t1", role: "owner" } as any,
    },
  });
  render(
    <Provider store={store}>
      <SupportTicketThread report={report} canReply={canReply} />
    </Provider>,
  );
}

describe("SupportTicketThread", () => {
  it("renders the ticket title, status badge, and original body", () => {
    renderThread();
    expect(screen.getByText("Billing question")).toBeInTheDocument();
    expect(screen.getByText("Open")).toBeInTheDocument();
    expect(screen.getByText("Where do I see my invoices?")).toBeInTheDocument();
  });

  it("names a support request the way the emails do, and no other kind of report", () => {
    const id = "1a2b3c4d-0000-0000-0000-000000000000";
    server.use(http.get(`http://localhost/api/v1/feedback/${id}/messages`, () => HttpResponse.json([])));
    renderThread(true, { ...REPORT, id });
    expect(screen.getByText("SR-1A2B3C4D")).toBeInTheDocument();
    cleanup();

    renderThread(true, { ...REPORT, id, type: "BugReport" });
    expect(screen.queryByText("SR-1A2B3C4D")).not.toBeInTheDocument();
  });

  it.each([
    [undefined, null],
    [0, null],
    [1, "1 picture is no longer kept."],
    [2, "2 pictures are no longer kept."],
  ])("with %s pictures deleted by now", (removedPictureCount, sentence) => {
    renderThread(true, { ...REPORT, ...(removedPictureCount === undefined ? {} : { removedPictureCount }) });
    if (sentence === null) expect(screen.queryByText(/no longer kept/)).not.toBeInTheDocument();
    else expect(screen.getByText(sentence)).toBeInTheDocument();
  });

  it("renders every message once loaded", async () => {
    renderThread();
    expect(await screen.findByText("Any update?")).toBeInTheDocument();
    expect(screen.getByText("Looking into it now.")).toBeInTheDocument();
  });

  it("shows the reply box when canReply is true", () => {
    renderThread(true);
    expect(screen.getByPlaceholderText(/type a reply/i)).toBeInTheDocument();
  });

  it("hides the reply box when canReply is false", () => {
    renderThread(false);
    expect(screen.queryByPlaceholderText(/type a reply/i)).not.toBeInTheDocument();
  });

  it("sending a reply posts the message and clears the input", async () => {
    const user = userEvent.setup();
    renderThread();
    await screen.findByText("Any update?");

    await user.type(screen.getByPlaceholderText(/type a reply/i), "Thanks, appreciated.");
    await user.click(screen.getByRole("button", { name: /send reply/i }));

    await waitFor(() => expect(screen.getByPlaceholderText(/type a reply/i)).toHaveValue(""));
  });

  it("the send button is disabled when the reply box is empty", () => {
    renderThread();
    expect(screen.getByRole("button", { name: /send reply/i })).toBeDisabled();
  });

  it("renders attachment thumbnails when the report has them", () => {
    renderThread(true, { ...REPORT, attachmentUrls: ["https://cdn.example.com/screenshot.png"] });
    expect(screen.getByAltText("Feedback attachment")).toHaveAttribute(
      "src", "https://cdn.example.com/screenshot.png",
    );
    expect(screen.getByAltText("Feedback attachment").closest("a")).toHaveAttribute(
      "href", "https://cdn.example.com/screenshot.png",
    );
  });

  // A11Y3 (9 Dec 2026): the video branch is gone (no video can be attached since VID1). Every attachment is an
  // image thumbnail, whatever its file name says.
  it("has no video branch: every attachment renders as an image thumbnail", () => {
    renderThread(true, { ...REPORT, attachmentUrls: ["https://cdn.example.com/clip.mp4"] });
    expect(screen.getByAltText("Feedback attachment")).toHaveAttribute("src", "https://cdn.example.com/clip.mp4");
    expect(screen.getByRole("link")).toHaveAttribute("href", "https://cdn.example.com/clip.mp4");
  });

  it("renders no attachment section when there are none", () => {
    renderThread();
    expect(screen.queryByAltText("Feedback attachment")).not.toBeInTheDocument();
  });
});
