import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { ReactNode } from "react";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { helpApi } from "@/features/help/helpApi";
import { loadHelpContent, resetHelpContentForTests } from "@/features/help/loadHelpContent";
import { onboardingApi } from "@/features/help/onboardingApi";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/shared/components/ui/dropdown-menu";
import { Role } from "@/shared/types/roles";
import { supportApi } from "../supportApi";
import supportChatReducer from "../supportChatSlice";
import { AssistantHost } from "../components/AssistantHost";
import { PublicAssistant } from "../components/PublicAssistant";
import { closeAssistant, isAssistantOpen, openAssistant } from "../assistantWindow";
import { asSheet } from "./asSheet";

let searches: unknown[] = [];
let tourDone = true;
// No answer: the window is the articles (AssistantChat.test.tsx has the chat).
const server = setupServer(
  http.get("http://localhost/api/v1/support/config", () => new HttpResponse(null, { status: 503 })),
  http.get("http://localhost/api/v1/support/guest/config", () => new HttpResponse(null, { status: 503 })),
  http.post("http://localhost/api/v1/help/search-log", async ({ request }) => {
    searches.push(await request.json());
    return new HttpResponse(null, { status: 204 });
  }),
  http.get("http://localhost/api/v1/onboarding/tour-status", () => HttpResponse.json({ hasCompletedTour: tourDone })),
  http.post("http://localhost/api/v1/onboarding/tour-complete", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
);
beforeAll(async () => {
  server.listen({ onUnhandledFrame: "error" });
  // Loaded beforehand, so no test pays for the first import.
  await Promise.all([import("../components/AssistantWindow"), loadHelpContent()]);
});
beforeEach(() => { searches = []; tourDone = true; });
afterEach(() => {
  server.resetHandlers();
  act(() => closeAssistant());
  document.getElementById("root")?.remove();
});
afterAll(() => server.close());

function makeStore(role: Role | null, impersonation: object | null = null) {
  return configureStore({
    reducer: {
      auth: authReducer,
      [helpApi.reducerPath]: helpApi.reducer,
      [onboardingApi.reducerPath]: onboardingApi.reducer,
      [authApi.reducerPath]: authApi.reducer,
      [feedbackApi.reducerPath]: feedbackApi.reducer,
      [supportApi.reducerPath]: supportApi.reducer,
      supportChat: supportChatReducer,
    },
    middleware: (gd) => gd().concat(helpApi.middleware, onboardingApi.middleware, authApi.middleware, feedbackApi.middleware, supportApi.middleware),
    preloadedState: {
      auth: {
        user: role ? { id: "u1", email: "test@test.com" } : null, token: role ? "fake" : null, tenantId: role ? "t1" : null, role, impersonation,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

function Address() {
  const { pathname, search } = useLocation();
  return <p data-testid="address">{pathname + search}</p>;
}

/** The app inside #root, as in index.html, so what "the page waits" means can be checked. */
function renderAt(address: string, role: Role | null, page: ReactNode, impersonation: object | null = null) {
  const root = document.createElement("div");
  root.id = "root";
  document.body.append(root);
  const router = createMemoryRouter([{ path: "*", element: <><Address />{page}</> }], { initialEntries: [address] });
  return { router, ...render(<Provider store={makeStore(role, impersonation)}><RouterProvider router={router} /></Provider>, { container: root }) };
}

const button = () => screen.getByRole("button", { name: "Open help" });
const openWindow = async (user: ReturnType<typeof userEvent.setup>) => {
  await user.click(button());
  const help = await screen.findByRole("dialog", { name: "Help" });
  // It asks the server first whether the assistant is on, and shows that it is loading until it knows.
  await waitFor(() => expect(within(help).queryByText("Loading help…")).not.toBeInTheDocument());
  return help;
};

describe("the help window beside the page", () => {
  it("doesn't block the page: no modal, no inert, and the page can still be typed in", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <><AssistantHost /><input aria-label="A field of the page" /></>);

    const help = await openWindow(user);
    expect(help).not.toHaveAttribute("aria-modal");
    expect(document.getElementById("root")!.inert).not.toBe(true);
    await user.type(screen.getByLabelText("A field of the page"), "abc");

    expect(screen.getByLabelText("A field of the page")).toHaveValue("abc");
    expect(help).toBeInTheDocument();
  });

  it("takes the focus into its search, and Escape and Close give it back to where it was", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <><AssistantHost /><button type="button">Of the page</button></>);
    screen.getByRole("button", { name: "Of the page" }).focus();
    await user.keyboard("{Shift>}?{/Shift}");
    await waitFor(() => expect(screen.getByRole("searchbox", { name: "Search help" })).toHaveFocus());

    await user.keyboard("{Escape}");

    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Of the page" })).toHaveFocus();

    const help = await openWindow(user);
    await user.click(within(help).getByRole("button", { name: "Close" }));
    expect(button()).toHaveFocus();
  });

  it("opened from a menu, it keeps the focus while the menu closes and later gives it to the menu's button", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, (
      <>
        <AssistantHost />
        <DropdownMenu modal={false}>
          <DropdownMenuTrigger>Account</DropdownMenuTrigger>
          <DropdownMenuContent><DropdownMenuItem onSelect={() => openAssistant({})}>Help and guides</DropdownMenuItem></DropdownMenuContent>
        </DropdownMenu>
      </>
    ));
    await user.click(screen.getByRole("button", { name: "Account" }));
    await user.click(await screen.findByRole("menuitem", { name: "Help and guides" }));

    await waitFor(() => expect(screen.queryByRole("menu")).not.toBeInTheDocument());
    await waitFor(() => expect(screen.getByRole("searchbox", { name: "Search help" })).toHaveFocus());
    await user.keyboard("{Escape}");
    expect(screen.getByRole("button", { name: "Account" })).toHaveFocus();
  });

  it("what had the focus is gone after a click inside: the focus goes to the new heading, never to the page's start", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <AssistantHost />);
    const help = await openWindow(user);

    const [first] = within(within(help).getByRole("tabpanel", { name: "All articles" })).getAllByRole("button");
    await user.click(first);

    await waitFor(() => expect(document.activeElement).toHaveAttribute("data-article-title"));
    await user.click(within(help).getByRole("button", { name: "Back" }));
    await waitFor(() => expect(help).toContainElement(document.activeElement as HTMLElement));
  });

  it("stays open and where it was when the next page has its own host, and closes on a page without one", async () => {
    const user = userEvent.setup();
    // Two pages with a host each, as the signed-in pages and /book have, and one without.
    const Pages = () => {
      const { pathname } = useLocation();
      if (pathname === "/dashboard") return <main><AssistantHost /></main>;
      if (pathname === "/book") return <section><AssistantHost /></section>;
      return <p>Sign in</p>;
    };
    const { router } = renderAt("/dashboard", Role.Owner, <Pages />);

    const help = await openWindow(user);
    await user.type(within(help).getByRole("searchbox"), "deposit");
    await act(() => router.navigate("/book"));

    expect(await screen.findByRole("dialog", { name: "Help" })).toBeInTheDocument();
    expect(screen.getByRole("searchbox")).toHaveValue("deposit");
    // The person moved on by themselves: the new page keeps the focus.
    expect(screen.getByRole("dialog")).not.toContainElement(document.activeElement as HTMLElement);

    await act(() => router.navigate("/login"));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    await act(() => router.navigate("/dashboard"));
    expect(button()).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("Shift+? does nothing under an open dialog", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <><AssistantHost /><div role="dialog" data-state="open" aria-label="Another" /></>);

    await user.keyboard("{Shift>}?{/Shift}");

    expect(isAssistantOpen()).toBe(false);
  });
});

describe("the help window as a sheet over the whole screen", () => {
  let media: ReturnType<typeof asSheet>;
  beforeEach(() => { media = asSheet(true); });
  afterEach(() => media.mockRestore());

  it("is modal, the page behind it waits, and the window itself has the focus, so no keyboard pops up", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <AssistantHost />);

    const help = await openWindow(user);

    expect(help).toHaveAttribute("aria-modal", "true");
    expect(document.getElementById("root")!.inert).toBe(true);
    expect(help).toHaveFocus();

    await user.click(within(help).getByRole("button", { name: "Close" }));
    expect(document.getElementById("root")!.inert).toBe(false);
    expect(document.documentElement).not.toHaveClass("overflow-hidden");
    expect(button()).toHaveFocus();
  });
});

describe("who gets what", () => {
  it.each([
    [Role.Client, false], [Role.Artist, true], [Role.Owner, true], [Role.Admin, false],
  ])("%s: the tour starts by itself and can be taken again; feedback only where the layout offers it", async (role, hasFeedback) => {
    const user = userEvent.setup();
    const onFeedback = vi.fn();
    renderAt("/x", role, <AssistantHost onFeedback={hasFeedback ? onFeedback : undefined} />);
    expect(button()).toHaveAttribute("data-tour", `${role}-help-button`);

    const help = await openWindow(user);
    expect(within(help).getByRole("button", { name: "Take the tour again" })).toBeInTheDocument();
    // The list of articles has one called "Send feedback" too: the action is the last button of that name.
    const feedback = within(help).queryAllByRole("button", { name: "Send feedback" }).at(-1);
    if (hasFeedback) {
      await user.click(feedback!);
      expect(onFeedback).toHaveBeenCalledTimes(1);
      expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    } else {
      expect(within(help).getAllByRole("button").at(-1)).toHaveTextContent("Take the tour again");
    }
  });

  it("while an admin looks at a studio there is no button, no window and no key for it (D13)", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Admin, <AssistantHost />, { studioId: "s1" });

    await user.keyboard("{Shift>}?{/Shift}");

    expect(screen.queryByRole("button", { name: "Open help" })).not.toBeInTheDocument();
    expect(isAssistantOpen()).toBe(false);
  });

  it("Talk to a person: a visitor goes to the contact page, the admin to the requests", async () => {
    const user = userEvent.setup();
    const { unmount } = renderAt("/pricing", null, <PublicAssistant />);
    expect(within(await openWindow(user)).getByRole("link", { name: "Talk to a person" })).toHaveAttribute("href", "/contact");
    unmount();
    act(() => closeAssistant());

    renderAt("/platform", Role.Admin, <AssistantHost />);
    expect(within(await openWindow(user)).getByRole("link", { name: "Open the support requests" })).toHaveAttribute("href", "/platform/feedback");
  });

  it("a visitor reads the visitor articles, takes no tour, and nothing they search for is sent", async () => {
    const user = userEvent.setup();
    renderAt("/discover", null, <PublicAssistant />);
    expect(button()).not.toHaveAttribute("data-tour");
    const help = await openWindow(user);

    expect(within(help).getByRole("heading", { name: "For this page" })).toBeInTheDocument();
    expect(within(help).queryByText("Find a client, appointment or page with quick search")).not.toBeInTheDocument();
    expect(within(help).queryByRole("button", { name: "Take the tour again" })).not.toBeInTheDocument();
    await user.type(within(help).getByRole("searchbox"), "studio");
    await new Promise((r) => setTimeout(r, 1200));
    expect(searches).toEqual([]);
  }, 10000);

  it("signed in on a public page, the window is the one for that role, without tours", async () => {
    tourDone = false;
    const user = userEvent.setup();
    renderAt("/discover", Role.Owner, <PublicAssistant />);
    const help = await openWindow(user);

    expect(within(help).getByText("Find a client, appointment or page with quick search")).toBeInTheDocument();
    expect(within(help).queryByRole("button", { name: "Take the tour again" })).not.toBeInTheDocument();
    expect(document.querySelector("[data-onboarding-tour]")).toBeNull();
  });
});

describe("the support request", () => {
  it("?chat=request opens it once and goes from the address", async () => {
    renderAt("/dashboard?tab=1&chat=request", Role.Owner, <AssistantHost />);

    const help = await screen.findByRole("dialog", { name: "Talk to a person" });
    expect(await within(help).findByLabelText("What's it about?")).toBeInTheDocument();
    expect(within(help).getByText("The TattooOS team reads this and answers here and by email.")).toBeInTheDocument();
    expect(screen.getByTestId("address")).toHaveTextContent(/^\/dashboard\?tab=1$/);

    await userEvent.click(within(help).getByRole("button", { name: "Back to help" }));
    expect(await screen.findByRole("dialog", { name: "Help" })).toBeInTheDocument();
  });

  it("does nothing for a visitor", async () => {
    renderAt("/discover?chat=request", null, <PublicAssistant />);
    expect(button()).toBeInTheDocument();
    expect(isAssistantOpen()).toBe(false);
  });

  it("a message that didn't go through stays in the form, and says where else to write", async () => {
    server.use(http.post("http://localhost/api/v1/support/requests", () => new HttpResponse(null, { status: 500 })));
    const user = userEvent.setup();
    renderAt("/dashboard?chat=request", Role.Owner, <AssistantHost />);
    await user.selectOptions(await screen.findByLabelText("What's it about?"), "How the app works");
    await user.type(screen.getByLabelText("Message"), "It shows the wrong week.");
    await user.click(screen.getByRole("button", { name: "Send message" }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent(/^That didn't go through\. Try again, or write to \S+@\S+\.$/);
    expect(within(alert).getByRole("link")).toHaveAttribute("href", expect.stringMatching(/^mailto:/));
    expect(screen.getByLabelText("Message")).toHaveValue("It shows the wrong week.");
  });
});

describe("an answer to a request", () => {
  const MINE = {
    type: "SupportRequest", studioName: "Ink Soul", submitterRole: "owner", createdAt: "2026-12-20T00:00:00Z", resolvedAt: null, status: "Open",
  };
  const answered = { ...MINE, id: "fb-new", title: "The calendar", body: "The calendar", hasNewAnswer: true };
  const older = { ...MINE, id: "fb-old", title: "An invoice", body: "An invoice", hasNewAnswer: false };
  let unread = 1;
  let read: string[] = [];
  beforeEach(() => {
    unread = 1;
    read = [];
    server.use(
      http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: unread })),
      http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([older, { ...answered, hasNewAnswer: unread > 0 }])),
      http.get("http://localhost/api/v1/feedback/:id/messages", ({ params }) => HttpResponse.json(params.id === "fb-new"
        ? [{ id: "m1", feedbackReportId: "fb-new", authorUserId: "a1", authorRole: "admin", body: "It's fixed.", createdAt: "2026-12-21T00:00:00Z" }] : [])),
      http.post("http://localhost/api/v1/support/requests/:id/read", ({ params }) => {
        read.push(String(params.id));
        unread = 0;
        return new HttpResponse(null, { status: 204 });
      }),
    );
  });

  it("puts a dot on the help button, opens that request first, and goes once it was read", async () => {
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <AssistantHost />);
    const dotted = await screen.findByRole("button", { name: "Open help. You have an answer" });
    expect(dotted.querySelector("[data-new-answer]")).not.toBeNull();

    await user.click(dotted);
    const help = await screen.findByRole("dialog", { name: "Talk to a person" });
    expect(await within(help).findByText("It's fixed.")).toBeInTheDocument();
    await waitFor(() => expect(read).toEqual(["fb-new"]));
    // The list is asked for again without a new answer in it. The one being read stays where it is.
    expect(within(help).getByText("It's fixed.")).toBeInTheDocument();
    expect(within(help).getByRole("button", { name: /An invoice/ })).toHaveAttribute("aria-expanded", "false");

    act(() => closeAssistant());
    await waitFor(() => expect(button()).toBeInTheDocument());
    expect(button().querySelector("[data-new-answer]")).toBeNull();
  });

  it("isn't read while the tab is in the background", async () => {
    const visibility = vi.spyOn(document, "visibilityState", "get").mockReturnValue("hidden");
    const user = userEvent.setup();
    renderAt("/dashboard", Role.Owner, <AssistantHost />);
    await user.click(await screen.findByRole("button", { name: "Open help. You have an answer" }));
    expect(await screen.findByText("It's fixed.")).toBeInTheDocument();
    expect(read).toEqual([]);

    visibility.mockReturnValue("visible");
    act(() => { document.dispatchEvent(new Event("visibilitychange")); });
    await waitFor(() => expect(read).toEqual(["fb-new"]));
    visibility.mockRestore();
  });

  it.each([["a visitor", null], ["the admin", Role.Admin]])("nobody asks for it for %s", async (_, role) => {
    let asked = 0;
    server.use(http.get("http://localhost/api/v1/support/requests/new-answers", () => { asked++; return HttpResponse.json({ count: 3 }); }));
    renderAt("/discover", role, role ? <AssistantHost /> : <PublicAssistant />);
    await new Promise((r) => setTimeout(r, 200));
    expect(button()).toBeInTheDocument();
    expect(asked).toBe(0);
  });

  it("someone with a request can write another one, and sees who got it", async () => {
    unread = 0;
    const sent: unknown[] = [];
    server.use(http.post("http://localhost/api/v1/support/requests", async ({ request }) => {
      sent.push(await request.json());
      return HttpResponse.json({ id: "fb-3", reference: "SR-1A2B3C4D", routedTo: "PlatformAdmin" }, { status: 201 });
    }));
    const user = userEvent.setup();
    renderAt("/dashboard?chat=request", Role.Owner, <AssistantHost />);
    const help = await screen.findByRole("dialog", { name: "Talk to a person" });
    await user.click(await within(help).findByRole("button", { name: "Write a new request" }));
    // What they had is still there, under the form.
    expect(within(help).getByRole("button", { name: /An invoice/ })).toBeInTheDocument();
    await user.selectOptions(within(help).getByLabelText("What's it about?"), "My account or signing in");
    await user.type(within(help).getByLabelText("Message"), "How do I change my email?");
    await user.click(within(help).getByRole("button", { name: "Send message" }));

    expect(await within(help).findByText(/^Sent\./)).toHaveTextContent(
      "Sent. The TattooOS team reads it and answers here and by email. Your number is SR-1A2B3C4D.");
    expect(sent).toHaveLength(1);
    expect(within(help).queryByLabelText("Message")).not.toBeInTheDocument();
  });
});

describe("a visitor's way to a person", () => {
  it("is a form in the window when the server takes requests from visitors", async () => {
    server.use(http.get("http://localhost/api/v1/support/guest/config", () =>
      HttpResponse.json({ assistantEnabled: false, screenshotsEnabled: false, guestRequestsEnabled: true })));
    const user = userEvent.setup();
    renderAt("/pricing", null, <PublicAssistant />);
    await user.click(await within(await openWindow(user)).findByRole("button", { name: "Talk to a person" }));

    const help = await screen.findByRole("dialog", { name: "Talk to a person" });
    expect(within(help).getByLabelText("Your email")).toBeInTheDocument();
    expect(within(help).getByText("The TattooOS team reads this and answers by email.")).toBeInTheDocument();
    expect(screen.getByTestId("address")).toHaveTextContent("/pricing");
  });
});

it("text loaded once stays readable offline; without it the window says so", async () => {
  const online = vi.spyOn(window.navigator, "onLine", "get").mockReturnValue(false);
  const user = userEvent.setup();
  const { unmount } = renderAt("/dashboard", Role.Owner, <AssistantHost />);
  expect(within(await openWindow(user)).getByRole("tab", { name: "All articles" })).toBeInTheDocument();
  unmount();
  act(() => closeAssistant());

  resetHelpContentForTests(() => Promise.reject(new TypeError("Failed to fetch")));
  renderAt("/dashboard", Role.Owner, <AssistantHost />);
  await openWindow(user);
  expect(await screen.findByRole("alert")).toHaveTextContent("Looks like you're offline. I'll be here when you're back.");
  resetHelpContentForTests();
  online.mockRestore();
});
