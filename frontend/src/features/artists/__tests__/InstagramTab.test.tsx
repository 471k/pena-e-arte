import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor, within, fireEvent } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { artistsApi } from "@/features/artists/artistsApi";
import type {
  InstagramConnectionStatus,
  InstagramPostItem,
  ConnectInstagramResponse,
} from "@/features/artists/artistsApi";
import { socialApi } from "@/features/social/socialApi";
import type { SocialLinkStatus } from "@/features/social/socialApi";
import { InstagramTab } from "@/features/artists/components/InstagramTab";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const ARTIST_ID = "artist-0001";

const DISCONNECTED_STATUS: InstagramConnectionStatus = {
  isConnected:  false,
  username:     null,
  lastSyncedAt: null,
  postCount:    0,
};

const CONNECTED_STATUS: InstagramConnectionStatus = {
  isConnected:  true,
  username:     "ink_artist",
  lastSyncedAt: "2026-07-01T10:00:00Z",
  postCount:    3,
};

const UNVERIFIED_SOCIAL_LINKS: SocialLinkStatus[] = [
  {
    platform: "Instagram", handle: "ink_artist", isVerified: false, verifiedAt: null,
    verificationMethod: null, isOAuthConfigured: true, isManualCheckSupported: true,
    hasPendingCode: false, pendingCodeExpiresAt: null,
  },
];

const VERIFIED_SOCIAL_LINKS: SocialLinkStatus[] = [
  {
    ...UNVERIFIED_SOCIAL_LINKS[0],
    isVerified: true, verifiedAt: "2026-07-01T10:00:00Z", verificationMethod: "OAuthConnect",
  },
];

const POSTS: InstagramPostItem[] = [
  { id: "post-1", instagramMediaId: "m1", mediaUrl: "https://img/1.jpg", thumbnailUrl: null, caption: "a", mediaType: "IMAGE", postedAt: "2026-07-01T09:00:00Z", isVisible: true },
  { id: "post-2", instagramMediaId: "m2", mediaUrl: "https://img/2.jpg", thumbnailUrl: null, caption: "b", mediaType: "IMAGE", postedAt: "2026-06-30T09:00:00Z", isVisible: true },
  { id: "post-3", instagramMediaId: "m3", mediaUrl: "https://img/3.jpg", thumbnailUrl: null, caption: "c", mediaType: "IMAGE", postedAt: "2026-06-29T09:00:00Z", isVisible: false },
];

let disconnectCalled = false;
let toggledPostId: string | null = null;
let toggledVisibility: boolean | null = null;

const server = setupServer(
  http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
    HttpResponse.json(DISCONNECTED_STATUS),
  ),
  http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/connect-url`, () =>
    HttpResponse.json({ authUrl: "https://api.instagram.com/oauth/authorize?x=1" } satisfies ConnectInstagramResponse),
  ),
  http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/posts`, () =>
    HttpResponse.json(POSTS),
  ),
  http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/social`, () =>
    HttpResponse.json(UNVERIFIED_SOCIAL_LINKS),
  ),
  http.put(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/posts/:postId/visibility`, async ({ params, request }) => {
    toggledPostId = params.postId as string;
    const body = (await request.json()) as { isVisible: boolean };
    toggledVisibility = body.isVisible;
    return new HttpResponse(null, { status: 204 });
  }),
  http.delete(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/disconnect`, () => {
    disconnectCalled = true;
    return new HttpResponse(null, { status: 204 });
  }),
  // SubscriptionGatedButton reads the subscription and the studio (D05 phase 4b): an active owner by default.
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "s-001", isActive: true, timezone: "Europe/Tirane", currency: "EUR" })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  disconnectCalled = false;
  toggledPostId = null;
  toggledVisibility = null;
  vi.clearAllMocks();
  cleanup();
});
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      [billingApi.reducerPath]: billingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
      auth: authReducer,
      ui:   uiReducer,
      [artistsApi.reducerPath]: artistsApi.reducer,
      [socialApi.reducerPath]:  socialApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware, artistsApi.middleware, socialApi.middleware),
    preloadedState: {
      auth: {
        user: { id: "u1", email: "owner@ink.test" },
        token: "fake-token",
        tenantId: "stud-0001",
        role: "owner",
        pendingReferralCode: null, impersonation: null,
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
      ui: { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderTab(canConnect = true, canManagePosts = true, isSelf = false, firstName?: string) {
  const store = makeStore();
  render(
    <Provider store={store}>
      <ul>
        <InstagramTab
          artistId={ARTIST_ID}
          canConnect={canConnect}
          canManagePosts={canManagePosts}
          isSelf={isSelf}
          firstName={firstName}
        />
      </ul>
    </Provider>,
  );
  return store;
}

describe("InstagramTab", () => {
  it("shows the Connect Instagram button and descriptive text when disconnected", async () => {
    renderTab();
    expect(await screen.findByRole("button", { name: /connect instagram/i })).toBeInTheDocument();
    expect(screen.getByText("Not linked")).toBeInTheDocument();
    expect(screen.getByText(
      "Connect the artist's Instagram to automatically show their latest posts on their public portfolio. Needs an Instagram Business or Creator account.",
    )).toBeInTheDocument();
  });

  it("uses second person on the artist's own profile and the first name when an owner views another artist", async () => {
    renderTab(true, true, true);
    expect(await screen.findByText(
      "Connect Instagram to automatically show your latest posts on your public portfolio. Needs an Instagram Business or Creator account.",
    )).toBeInTheDocument();
    cleanup();

    renderTab(true, true, false, "Rui");
    expect(await screen.findByText(
      "Connect Rui's Instagram to automatically show their latest posts on their public portfolio. Needs an Instagram Business or Creator account.",
    )).toBeInTheDocument();
  });

  it("read-only viewer: status badge but no Connect button and no promise-with-no-button pitch", async () => {
    renderTab(false, false);
    expect(await screen.findByText("Not linked")).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    expect(screen.queryByText(/automatically show/i)).not.toBeInTheDocument();
  });

  it("clicking Connect Instagram opens a blank tab synchronously, then navigates it to the authUrl", async () => {
    const popup = { location: { href: "" }, close: vi.fn() };
    const openSpy = vi.spyOn(window, "open").mockReturnValue(popup as unknown as Window);
    const user = userEvent.setup();
    renderTab();

    await user.click(await screen.findByRole("button", { name: /connect instagram/i }));

    // Opened with no args resolved yet — proves it fires before the async fetch,
    // preserving the user-gesture trust that lets browsers allow the popup.
    expect(openSpy).toHaveBeenCalledWith("about:blank", "_blank");
    await waitFor(() => {
      expect(popup.location.href).toBe("https://api.instagram.com/oauth/authorize?x=1");
    });

    openSpy.mockRestore();
  });

  it("shows an error toast when the browser blocks the pop-up", async () => {
    const openSpy = vi.spyOn(window, "open").mockReturnValue(null);
    const user = userEvent.setup();
    renderTab();

    await user.click(await screen.findByRole("button", { name: /connect instagram/i }));

    await waitFor(() => {
      expect(toast.error).toHaveBeenCalledWith("Pop-up blocked. Allow pop-ups for this site and try again.");
    });

    openSpy.mockRestore();
  });

  it("shows username, post count badge, and Disconnect button when connected", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    renderTab();

    expect(await screen.findByText("@ink_artist")).toBeInTheDocument();
    expect(screen.getByText(/3 posts/)).toBeInTheDocument();
    expect(screen.getByText(/last synced/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Disconnect Instagram" })).toBeInTheDocument();
  });

  it("shows the Verified badge when the Instagram social link is verified", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/social`, () =>
        HttpResponse.json(VERIFIED_SOCIAL_LINKS),
      ),
    );
    renderTab();

    await screen.findByText("@ink_artist");
    expect(await screen.findByText(/verified/i)).toBeInTheDocument();
  });

  it("does not show the Verified badge when the Instagram social link is unverified", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    renderTab();

    await screen.findByText("@ink_artist");
    expect(screen.queryByText(/verified/i)).not.toBeInTheDocument();
  });

  it("renders one <img> per synced post", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    renderTab();

    await screen.findByText("@ink_artist");
    await waitFor(() => {
      expect(screen.getAllByRole("img")).toHaveLength(3);
    });
  });

  it("clicking the visibility toggle calls PUT .../posts/:postId/visibility", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    const user = userEvent.setup();
    renderTab();

    await screen.findByText("@ink_artist");
    await waitFor(() => expect(screen.getAllByRole("img")).toHaveLength(3));

    const [hideButton] = screen.getAllByRole("button", { name: /hide from portfolio/i });
    await user.click(hideButton);

    await waitFor(() => {
      expect(toggledPostId).toBe("post-1");
      expect(toggledVisibility).toBe(false);
    });
  });

  it("clicking Disconnect asks in a themed dialog (never window.confirm), then calls DELETE .../instagram/disconnect", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    const confirmSpy = vi.spyOn(window, "confirm");
    const user = userEvent.setup();
    renderTab();

    await screen.findByText("@ink_artist");
    await user.click(screen.getByRole("button", { name: "Disconnect Instagram" }));

    const dialog = await screen.findByRole("dialog", { name: /disconnect instagram\?/i });
    expect(within(dialog).getByText(/synced instagram posts will be removed from their portfolio/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Cancel" })).toHaveFocus();
    expect(disconnectCalled).toBe(false);

    await user.click(within(dialog).getByRole("button", { name: "Disconnect" }));

    await waitFor(() => expect(disconnectCalled).toBe(true));
    expect(confirmSpy).not.toHaveBeenCalled();
    confirmSpy.mockRestore();
  });
});

// RUN9 IG-NOW: right after connecting, the tab waits for the import enqueued on connect.
describe("InstagramTab — the import after connecting", () => {
  const WAITING_STATUS: InstagramConnectionStatus = {
    isConnected: true, username: "ink_artist", lastSyncedAt: null, postCount: 0,
  };
  const SYNCED_STATUS: InstagramConnectionStatus = {
    isConnected: true, username: "ink_artist", lastSyncedAt: "2026-12-12T10:00:00Z", postCount: 3,
  };

  // Short intervals instead of fake timers: MSW answers on real timers, and the same behaviour is
  // proven (polling stops once lastSyncedAt arrives, or after the give-up time).
  function renderWaiting(pollMs: number, giveUpMs: number) {
    const store = makeStore();
    render(
      <Provider store={store}>
        <ul>
          <InstagramTab
            artistId={ARTIST_ID} canConnect canManagePosts isSelf
            importPollMs={pollMs} importGiveUpMs={giveUpMs}
          />
        </ul>
      </Provider>,
    );
  }

  const pause = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

  it("shows 'Importing…' while waiting, then the posts, and stops polling once lastSyncedAt is set", async () => {
    let statusCalls = 0;
    let synced = false;
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () => {
        statusCalls++;
        if (statusCalls >= 3) synced = true;
        return HttpResponse.json(synced ? SYNCED_STATUS : WAITING_STATUS);
      }),
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/posts`, () =>
        HttpResponse.json(synced ? POSTS : []),
      ),
    );
    renderWaiting(40, 10_000);

    expect(await screen.findByText("Importing your Instagram posts… this usually takes under a minute.")).toBeInTheDocument();

    await waitFor(() => expect(screen.getAllByRole("img")).toHaveLength(3));
    expect(screen.queryByText(/importing your instagram posts/i)).not.toBeInTheDocument();

    const callsWhenSynced = statusCalls;
    await pause(250);
    expect(statusCalls).toBe(callsWhenSynced);
  });

  it("after the give-up time with nothing imported, says the posts will come with the nightly import and stops polling", async () => {
    let statusCalls = 0;
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () => {
        statusCalls++;
        return HttpResponse.json(WAITING_STATUS);
      }),
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/posts`, () => HttpResponse.json([])),
    );
    renderWaiting(30, 200);

    expect(await screen.findByText(
      "Your posts haven't arrived yet. They'll appear after the next nightly import.",
      undefined,
      { timeout: 3_000 },
    )).toBeInTheDocument();

    const callsAtGiveUp = statusCalls;
    await pause(250);
    expect(statusCalls).toBe(callsAtGiveUp);
  });

  it("synced with no photo posts: says videos and Reels aren't shown", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json({ ...SYNCED_STATUS, postCount: 0 }),
      ),
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/posts`, () => HttpResponse.json([])),
    );
    renderWaiting(40, 10_000);

    expect(await screen.findByText(
      "No photo posts found on this Instagram account. Videos and Reels aren't shown.",
    )).toBeInTheDocument();
    expect(screen.queryByText(/nightly job will run/i)).not.toBeInTheDocument();
  });
});

// RUN9 IG-URL: Instagram's image links expire; a tile whose image fails is hidden, not shown broken.
describe("InstagramTab — failed images", () => {
  it("hides a tile whose image fails to load and keeps the others", async () => {
    server.use(
      http.get(`http://localhost/api/v1/artists/${ARTIST_ID}/instagram/status`, () =>
        HttpResponse.json(CONNECTED_STATUS),
      ),
    );
    renderTab();

    await waitFor(() => expect(screen.getAllByRole("img")).toHaveLength(3));
    fireEvent.error(screen.getAllByRole("img")[0]);

    await waitFor(() => expect(screen.getAllByRole("img")).toHaveLength(2));
  });
});
