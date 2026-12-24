import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import type { RequestDraft } from "@/features/support/requestDraft";
import { Role } from "@/shared/types/roles";
import { feedbackApi } from "../feedbackApi";
import type { SendSupportRequest, SupportRequestSent } from "../feedback.types";
import { SupportRequestForm } from "../components/SupportRequestForm";

const REQUESTS = "http://localhost/api/v1/support/requests";
const SENT: SupportRequestSent = { id: "fb-new", reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" };
const TEXT = "I can't find the billing page.";
const TEAM_READS = "The TattooOS team reads this and answers here and by email.";
const STUDIO_WONT = "The TattooOS team reads this. Your studio won't see it.";
let captured: SendSupportRequest[] = [];

const server = setupServer(
  http.post(REQUESTS, async ({ request }) => {
    captured.push(await request.json() as SendSupportRequest);
    return HttpResponse.json(SENT, { status: 201 });
  }),
  http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([])),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { captured = []; });
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function renderForm({ role = Role.Client, tenantId = "t1", draft }: { role?: Role; tenantId?: string | null; draft?: RequestDraft } = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, [feedbackApi.reducerPath]: feedbackApi.reducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(feedbackApi.middleware, authApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake", tenantId, role } as any,
    },
  });
  const onSent = vi.fn<(sent: SupportRequestSent) => void>();
  render(<Provider store={store}><SupportRequestForm draft={draft} onSent={onSent} /></Provider>);
  return { onSent, user: userEvent.setup() };
}
const send = () => screen.getByRole("button", { name: /send message/i });
const fill = async (user: ReturnType<typeof userEvent.setup>, category = "How the app works", text = TEXT) => {
  await user.selectOptions(screen.getByLabelText("What's it about?"), category);
  await user.type(screen.getByLabelText("Message"), text);
};
const studio = (studioId: string, name: string) => ({ studioId, name, slug: name, city: "Porto", coverImageUrl: null, isStudioActive: true });

// An owner isn't asked who should read it; that question has its own tests below.
describe("SupportRequestForm", () => {
  it("asks what it's about and for the message, and says who reads it", () => {
    renderForm({ role: Role.Owner });
    expect(screen.getByLabelText("What's it about?")).toHaveValue("");
    expect(screen.getByLabelText("Message")).toHaveValue("");
    expect(screen.getByText(TEAM_READS)).toBeInTheDocument();
  });

  it("shows a validation error for a message under 10 characters, and one for no topic", async () => {
    const { user, onSent } = renderForm({ role: Role.Owner });
    await user.type(screen.getByLabelText("Message"), "   short    ");
    await user.click(send());

    expect(await screen.findByText(/at least 10 characters/i)).toBeInTheDocument();
    expect(screen.getByLabelText("Message")).toHaveAccessibleDescription(/at least 10 characters/i);
    expect(screen.getByLabelText("What's it about?")).toHaveAccessibleDescription("Pick what it's about.");
    expect(captured).toEqual([]);
    expect(onSent).not.toHaveBeenCalled();
  });

  it("sends to the team and hands on what the server says", async () => {
    const { user, onSent } = renderForm({ role: Role.Owner });
    await fill(user);
    await user.click(send());

    await waitFor(() => expect(onSent).toHaveBeenCalledWith(SENT));
    expect(captured).toEqual([
      { text: TEXT, category: "Platform", reader: "PlatformAdmin", aboutStudioOwner: false, studioId: null, conversationId: null },
    ]);
  });

  it("keeps what they wrote when it doesn't go through, and can be sent again", async () => {
    server.use(http.post(REQUESTS, () => new HttpResponse(null, { status: 500 }), { once: true }));
    const { user, onSent } = renderForm({ role: Role.Owner });
    await fill(user);
    await user.click(send());

    expect(await screen.findByRole("alert")).toHaveTextContent(/didn't go through/);
    expect(screen.getByLabelText("Message")).toHaveValue(TEXT);
    await user.click(send());
    await waitFor(() => expect(onSent).toHaveBeenCalledOnce());
  });

  it("comes filled in from the chat, and goes without the chat when that is gone by now", async () => {
    server.use(http.post(REQUESTS, async ({ request }) => {
      captured.push(await request.json() as SendSupportRequest);
      return HttpResponse.json({ title: "Not found" }, { status: 404 });
    }, { once: true }));
    const { user, onSent } = renderForm({ role: Role.Owner, draft: { text: TEXT, conversationId: "chat-1", teamOnly: false, toStudio: false, pictures: [] } });
    expect(screen.getByLabelText("Message")).toHaveValue(TEXT);
    await user.selectOptions(screen.getByLabelText("What's it about?"), "Something else");
    await user.click(send());

    await waitFor(() => expect(onSent).toHaveBeenCalledOnce());
    expect(captured.map((r) => r.conversationId)).toEqual(["chat-1", null]);
  });
});

describe("Who should read this?", () => {
  const mine = () => screen.getByRole("radio", { name: "My studio" });

  it("has to be answered, and the line under it follows the choice", async () => {
    const { user } = renderForm();
    expect(screen.queryByText(TEAM_READS)).not.toBeInTheDocument();
    await fill(user);
    await user.click(send());
    expect(await screen.findByText("Pick who should read this.")).toBeInTheDocument();
    expect(captured).toEqual([]);

    await user.click(mine());
    expect(screen.getByText("Your studio's owner reads this and answers here and by email.")).toBeInTheDocument();
    await user.click(screen.getByRole("checkbox", { name: "This is about the studio owner" }));
    expect(screen.getByText(STUDIO_WONT)).toBeInTheDocument();
    await user.click(send());
    await waitFor(() => expect(captured).toHaveLength(1));
    expect(captured[0]).toMatchObject({ reader: "StudioOwner", aboutStudioOwner: true, studioId: null });
  });

  it("changing to the team takes the box about the owner away, and its tick", async () => {
    const { user } = renderForm({ role: Role.Artist });
    await fill(user);
    await user.click(mine());
    await user.click(screen.getByRole("checkbox", { name: "This is about the studio owner" }));
    await user.click(screen.getByRole("radio", { name: "The TattooOS team" }));

    expect(screen.queryByRole("checkbox")).not.toBeInTheDocument();
    expect(screen.getByText(TEAM_READS)).toBeInTheDocument();
    await user.click(send());
    await waitFor(() => expect(captured[0]).toMatchObject({ reader: "PlatformAdmin", aboutStudioOwner: false }));
  });

  it("starts with the studio picked when the assistant offered to let it know", async () => {
    const { user } = renderForm({ draft: { text: TEXT, conversationId: "chat-1", teamOnly: false, toStudio: true, pictures: [] } });
    expect(mine()).toBeChecked();
    await user.selectOptions(screen.getByLabelText("What's it about?"), "A booking or my studio");
    await user.click(send());
    await waitFor(() => expect(captured[0]).toMatchObject({ reader: "StudioOwner", conversationId: "chat-1" }));
  });

  it("isn't asked after a chat about something serious", () => {
    renderForm({ draft: { text: TEXT, conversationId: "chat-1", teamOnly: true, toStudio: false, pictures: [] } });
    expect(screen.queryByRole("radio")).not.toBeInTheDocument();
    expect(screen.getByText(STUDIO_WONT)).toBeInTheDocument();
  });

  it("isn't asked of an owner, who would ask themselves", () => {
    renderForm({ role: Role.Owner });
    expect(screen.queryByRole("radio")).not.toBeInTheDocument();
    expect(screen.getByText(TEAM_READS)).toBeInTheDocument();
  });

  it("someone in no studio picks one of theirs", async () => {
    server.use(http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([studio("s1", "Ink Soul"), studio("s2", "Blackwork")])));
    const { user } = renderForm({ tenantId: null });
    await user.click(await screen.findByRole("radio", { name: "My studio" }));
    await user.selectOptions(screen.getByLabelText("Which studio?"), "Blackwork");
    await fill(user);
    await user.click(send());
    await waitFor(() => expect(captured[0]).toMatchObject({ reader: "StudioOwner", studioId: "s2" }));
  });

  it("with one studio there is nothing to pick, and with none only the team is there", async () => {
    server.use(http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([studio("s1", "Ink Soul")])));
    const { user } = renderForm({ tenantId: null });
    expect(screen.queryByRole("radio")).not.toBeInTheDocument();
    await user.click(await screen.findByRole("radio", { name: "My studio" }));
    expect(screen.queryByLabelText("Which studio?")).not.toBeInTheDocument();
    await fill(user);
    await user.click(send());
    await waitFor(() => expect(captured[0]).toMatchObject({ studioId: "s1" }));
  });
});
