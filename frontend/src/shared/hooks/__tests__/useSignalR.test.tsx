import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { renderHook, act, cleanup } from "@testing-library/react";
import { Provider } from "react-redux";
import { configureStore, type EnhancedStore } from "@reduxjs/toolkit";
import React from "react";

import authReducer from "@/features/auth/authSlice";
import { Role } from "@/shared/types/roles";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { designsApi } from "@/features/designs/designsApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { useSignalR } from "../useSignalR";

// ── SignalR mock ───────────────────────────────────────────────────────────────
// vi.mock is hoisted above imports by Vitest's static analysis, so variables
// defined with vi.hoisted() are guaranteed to exist when the factory runs.

interface MockHub {
  reconnected?:  (connectionId?: string) => void;
  reconnecting?: (error?: Error) => void;
  closed?:       (error?: Error) => void;
  invokes:       unknown[][];
  starts:        number;
  /** The accessTokenFactory the hook gave this connection (RT4). */
  accessToken?:  () => string | Promise<string>;
}

const { mockOn, mockStart, mockInvoke, mockStop, eventHandlers, hubs } = vi.hoisted(() => {
  const eventHandlers: Record<string, () => void> = {};
  // One entry per hub path ("/hubs/schedule", ...), replaced each time the hook builds a new
  // connection: the lifecycle callbacks the hook registered, every invoke made on that connection,
  // and how many times it was started.
  const hubs: Record<string, MockHub> = {};
  return {
    eventHandlers,
    hubs,
    mockStop:   vi.fn().mockResolvedValue(undefined),
    mockInvoke: vi.fn().mockResolvedValue(undefined),
    mockStart:  vi.fn().mockResolvedValue(undefined),
    mockOn:     vi.fn((event: string, handler: () => void) => {
      eventHandlers[event] = handler;
    }),
  };
});

vi.mock("@microsoft/signalr", () => {
  // HubConnectionBuilder is used with `new`, so the mock must be a constructor.
  function HubConnectionBuilder(this: Record<string, unknown>) {
    let path = "";
    let accessToken: (() => string | Promise<string>) | undefined;
    this.withUrl               = vi.fn((url: string, options?: { accessTokenFactory?: () => string | Promise<string> }) => {
      path = url.slice(url.indexOf("/hubs/"));
      accessToken = options?.accessTokenFactory;
      return this;
    });
    this.withAutomaticReconnect = vi.fn().mockReturnValue(this);
    this.configureLogging      = vi.fn().mockReturnValue(this);
    this.build                 = vi.fn(() => {
      const hub: MockHub = { invokes: [], starts: 0, accessToken };
      hubs[path] = hub;
      return {
        on:             mockOn,
        onreconnected:  (callback: (connectionId?: string) => void) => { hub.reconnected = callback; },
        onreconnecting: (callback: (error?: Error) => void) => { hub.reconnecting = callback; },
        onclose:        (callback: (error?: Error) => void) => { hub.closed = callback; },
        start:          () => {
          hub.starts += 1;
          return mockStart() as Promise<void>;
        },
        invoke:        (...args: unknown[]) => {
          hub.invokes.push(args);
          return mockInvoke(...args) as Promise<unknown>;
        },
        stop:          mockStop,
      };
    });
  }

  return {
    HubConnectionBuilder,
    LogLevel: { Warning: 2 },
  };
});

// ── Store helper ───────────────────────────────────────────────────────────────

// eslint-disable-next-line @typescript-eslint/no-explicit-any
function makeStore(): EnhancedStore<any> {
  return configureStore({
    reducer: {
      auth:                              authReducer,
      notifications:                     notificationsReducer,
      [appointmentsApi.reducerPath]:     appointmentsApi.reducer,
      [designsApi.reducerPath]:          designsApi.reducer,
      [notificationsApi.reducerPath]:    notificationsApi.reducer,
    },
    middleware: (gd) =>
      gd().concat(
        appointmentsApi.middleware,
        designsApi.middleware,
        notificationsApi.middleware,
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      ) as any,
    preloadedState: {
      auth: {
        user:                { id: "u1", email: "owner@test.com" },
        token:               "fake-jwt-token",
        tenantId:            "studio-0001",
        role:                Role.Owner,
        pendingReferralCode: null, impersonation: null,
        refreshToken:        null,
      },
    },
  });
}

function renderSignalR(store: ReturnType<typeof makeStore>, studioId: string | null) {
  const wrapper = ({ children }: { children: React.ReactNode }) => (
    <Provider store={store}>{children}</Provider>
  );
  return renderHook(() => useSignalR(studioId), { wrapper });
}

const HUB_PATHS = ["/hubs/schedule", "/hubs/design", "/hubs/notification"] as const;

/**
 * What the browser does after a dropped connection: SignalR's automatic reconnect opens a new
 * connection (new id, in no group) and then calls the onreconnected callback.
 */
function forceReconnect(path: (typeof HUB_PATHS)[number]) {
  const reconnected = hubs[path]?.reconnected;
  if (!reconnected) throw new Error(`No reconnect handler was registered on ${path}`);
  reconnected("new-connection-id");
}

function dispatchedTypes(spy: ReturnType<typeof vi.spyOn>): string[] {
  return spy.mock.calls.map(([a]: [unknown]) => (a as { type: string }).type);
}

/** Every tag the hook invalidated on one RTK Query slice, flattened. */
function invalidatedTags(spy: ReturnType<typeof vi.spyOn>, actionType: string): unknown[] {
  return spy.mock.calls
    .map(([a]: [unknown]) => a as { type: string; payload?: unknown[] })
    .filter((a: { type: string }) => a.type === actionType)
    .flatMap((a: { payload?: unknown[] }) => a.payload ?? []);
}

function invalidatedNotificationTags(spy: ReturnType<typeof vi.spyOn>): unknown[] {
  return invalidatedTags(spy, notificationsApi.util.invalidateTags.type);
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("useSignalR", () => {
  let store: ReturnType<typeof makeStore>;
  let dispatchSpy: ReturnType<typeof vi.spyOn>;

  beforeEach(() => {
    for (const key of Object.keys(eventHandlers)) delete eventHandlers[key];
    for (const key of Object.keys(hubs)) delete hubs[key];
    mockInvoke.mockReset();
    mockInvoke.mockResolvedValue(undefined);
    mockOn.mockClear();
    mockStart.mockReset();
    mockStart.mockResolvedValue(undefined);
    mockInvoke.mockClear();
    mockStop.mockClear();

    store       = makeStore();
    dispatchSpy = vi.spyOn(store, "dispatch");
  });

  afterEach(() => {
    cleanup();
    vi.clearAllMocks();
  });

  // ── Connection lifecycle ─────────────────────────────────────────────────────

  it("does not open a connection when studioId is null", () => {
    renderSignalR(store, null);
    expect(mockStart).not.toHaveBeenCalled();
  });

  it("does not open a connection when token is absent", () => {
    const noAuthStore = configureStore({
      reducer: {
        auth:                           authReducer,
        [appointmentsApi.reducerPath]:  appointmentsApi.reducer,
        [designsApi.reducerPath]:       designsApi.reducer,
        [notificationsApi.reducerPath]: notificationsApi.reducer,
      },
      preloadedState: {
        auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null, refreshToken: null },
      },
    });

    const wrapper = ({ children }: { children: React.ReactNode }) => (
      <Provider store={noAuthStore}>{children}</Provider>
    );
    renderHook(() => useSignalR("studio-0001"), { wrapper });

    expect(mockStart).not.toHaveBeenCalled();
  });

  it("opens a connection and joins the studio when studioId and token are present", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush microtasks */ });

    // Three hubs: schedule, design, notification
    expect(mockStart).toHaveBeenCalledTimes(3);
    expect(mockInvoke).toHaveBeenCalledWith("JoinStudio", "studio-0001");
  });

  // ── RT4: the token a connection (re)connects with ───────────────────────────
  // The server closes a hub connection when its access token expires; the automatic reconnect asks
  // the factory again. A renewal must not tear the connections down (they used to be rebuilt on
  // every renewal), and the factory must give the current token, not the one from the first connect.

  it("a token renewal keeps the open connections, and a reconnect then sends the renewed token", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    const opened = HUB_PATHS.map((path) => hubs[path]);

    await act(async () => {
      store.dispatch({ type: "auth/setCredentials", payload: {
        user: { id: "u1", email: "owner@test.com" }, token: "renewed-jwt-token", refreshToken: null,
        tenantId: "studio-0001", role: Role.Owner,
      } });
    });

    expect(HUB_PATHS.map((path) => hubs[path])).toEqual(opened);
    expect(mockStop).not.toHaveBeenCalled();
    for (const path of HUB_PATHS) {
      expect(hubs[path].starts).toBe(1);
      await expect(Promise.resolve(hubs[path].accessToken?.())).resolves.toBe("renewed-jwt-token");
    }
  });

  it("a reconnect after the server closed at token expiry joins the studio again", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    await act(async () => { forceReconnect("/hubs/schedule"); });

    expect(hubs["/hubs/schedule"].invokes).toEqual([
      ["JoinStudio", "studio-0001"],
      ["JoinStudio", "studio-0001"],
    ]);
  });

  it("switching studio account (a new identity) rebuilds the connections", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    const first = hubs["/hubs/schedule"];

    await act(async () => {
      store.dispatch({ type: "auth/setCredentials", payload: {
        user: { id: "u2", email: "other@test.com" }, token: "other-jwt-token", refreshToken: null,
        tenantId: "studio-0001", role: Role.Owner,
      } });
    });
    await act(async () => { /* flush the new connections */ });

    expect(hubs["/hubs/schedule"]).not.toBe(first);
    expect(mockStop).toHaveBeenCalled();
  });

  // ── Re-join after a dropped connection ───────────────────────────────────────
  // A studio group belongs to the connection. After a drop SignalR reconnects with a new connection
  // that is in no group, so without a second JoinStudio the tab is connected and hears nothing.

  it("joins the studio once on each of the three hubs at start", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    for (const path of HUB_PATHS) {
      expect(hubs[path].invokes).toEqual([["JoinStudio", "studio-0001"]]);
    }
  });

  it("a forced disconnect re-joins the studio on all three hubs", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    await act(async () => {
      for (const path of HUB_PATHS) forceReconnect(path);
    });

    for (const path of HUB_PATHS) {
      expect(hubs[path].invokes).toEqual([
        ["JoinStudio", "studio-0001"],
        ["JoinStudio", "studio-0001"],
      ]);
    }
  });

  it("re-joins after every reconnect, not only the first", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    await act(async () => { forceReconnect("/hubs/schedule"); });
    await act(async () => { forceReconnect("/hubs/schedule"); });

    expect(hubs["/hubs/schedule"].invokes).toHaveLength(3);
  });

  it("only the hub that reconnected re-joins", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    await act(async () => { forceReconnect("/hubs/design"); });

    expect(hubs["/hubs/design"].invokes).toHaveLength(2);
    expect(hubs["/hubs/schedule"].invokes).toHaveLength(1);
    expect(hubs["/hubs/notification"].invokes).toHaveLength(1);
  });

  it("re-joins the studio that is active now, not the one the tab started with", async () => {
    const wrapper = ({ children }: { children: React.ReactNode }) => (
      <Provider store={store}>{children}</Provider>
    );
    const { rerender } = renderHook(({ id }: { id: string }) => useSignalR(id), {
      wrapper,
      initialProps: { id: "studio-0001" },
    });
    await act(async () => { /* flush connection start */ });

    rerender({ id: "studio-0002" });
    await act(async () => { /* flush the new connections */ });

    await act(async () => {
      for (const path of HUB_PATHS) forceReconnect(path);
    });

    for (const path of HUB_PATHS) {
      expect(hubs[path].invokes).toEqual([
        ["JoinStudio", "studio-0002"],
        ["JoinStudio", "studio-0002"],
      ]);
    }
  });

  it("after the schedule hub re-joins, appointments and payments are refetched and nothing else", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    await act(async () => { forceReconnect("/hubs/schedule"); });

    const types = dispatchedTypes(dispatchSpy);
    expect(types).toContain(appointmentsApi.util.invalidateTags.type);
    expect(types).toContain(paymentsApi.util.invalidateTags.type);
    expect(types).not.toContain(designsApi.util.invalidateTags.type);
    expect(types).not.toContain(notificationsApi.util.invalidateTags.type);
  });

  it("after the design hub re-joins, designs are refetched and nothing else", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    await act(async () => { forceReconnect("/hubs/design"); });

    const types = dispatchedTypes(dispatchSpy);
    expect(types).toContain(designsApi.util.invalidateTags.type);
    expect(types).not.toContain(appointmentsApi.util.invalidateTags.type);
    expect(types).not.toContain(notificationsApi.util.invalidateTags.type);
  });

  it("after the notification hub re-joins, the notification list and reminder history are refetched", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    await act(async () => { forceReconnect("/hubs/notification"); });

    const types = dispatchedTypes(dispatchSpy);
    expect(types).toContain(notificationsApi.util.invalidateTags.type);
    expect(types).toContain(remindersApi.util.invalidateTags.type);
    expect(types).not.toContain(appointmentsApi.util.invalidateTags.type);
    expect(types).not.toContain(designsApi.util.invalidateTags.type);
  });

  it("after the notification hub re-joins, the bell's unread count is asked for again", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    await act(async () => { forceReconnect("/hubs/notification"); });

    expect(invalidatedNotificationTags(dispatchSpy)).toContain("NotificationUnreadCount");
  });

  it("refetches only after the re-join has finished, so nothing sent in between is missed", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    let finishJoin: () => void = () => {};
    mockInvoke.mockReturnValueOnce(new Promise<void>((resolve) => { finishJoin = resolve; }));

    await act(async () => { forceReconnect("/hubs/design"); });
    expect(dispatchedTypes(dispatchSpy)).not.toContain(designsApi.util.invalidateTags.type);

    await act(async () => { finishJoin(); });
    expect(dispatchedTypes(dispatchSpy)).toContain(designsApi.util.invalidateTags.type);
  });

  it("still refetches when the re-join fails, and the failure is not thrown", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();
    mockInvoke.mockRejectedValueOnce(new Error("connection closed during the join"));

    await act(async () => { forceReconnect("/hubs/schedule"); });

    expect(dispatchedTypes(dispatchSpy)).toContain(appointmentsApi.util.invalidateTags.type);
  });

  it("events keep working after a re-join", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    await act(async () => { forceReconnect("/hubs/design"); });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignUploaded"](); });

    expect(dispatchedTypes(dispatchSpy)).toContain(designsApi.util.invalidateTags.type);
  });

  // ── DesignUploaded — the critical regression guard ──────────────────────────

  it("DesignUploaded dispatches designsApi tag invalidation", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignUploaded"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).toContain(designsApi.util.invalidateTags.type);
  });

  it("DesignUploaded does NOT dispatch appointmentsApi tag invalidation", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignUploaded"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).not.toContain(appointmentsApi.util.invalidateTags.type);
  });

  it("DesignUploaded does NOT dispatch notificationsApi tag invalidation", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignUploaded"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).not.toContain(notificationsApi.util.invalidateTags.type);
  });

  // ── Appointment events ───────────────────────────────────────────────────────

  it.each([
    "AppointmentCreated",
    "AppointmentConfirmed",
    "AppointmentCompleted",
    "AppointmentNoShow",
    "AppointmentCancelled",
    "AppointmentUpdated",
    "AppointmentArtistAssigned",
  ])("%s dispatches appointmentsApi tag invalidation", async (event) => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers[event](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).toContain(appointmentsApi.util.invalidateTags.type);
  });

  it.each([
    "AppointmentCreated",
    "AppointmentConfirmed",
    "AppointmentCompleted",
    "AppointmentNoShow",
    "AppointmentCancelled",
    "AppointmentUpdated",
    "AppointmentArtistAssigned",
  ])("%s does NOT dispatch designsApi tag invalidation", async (event) => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers[event](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).not.toContain(designsApi.util.invalidateTags.type);
  });

  // ── Notification event ───────────────────────────────────────────────────────

  it("NotificationReceived dispatches notificationsApi tag invalidation", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["NotificationReceived"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).toContain(notificationsApi.util.invalidateTags.type);
  });

  it("NotificationReceived also refreshes the manual-reminder history", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["NotificationReceived"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).toContain(remindersApi.util.invalidateTags.type);
  });

  it("NotificationReceived does NOT dispatch designsApi tag invalidation", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["NotificationReceived"](); });

    const types = dispatchSpy.mock.calls.map(([a]: [unknown]) =>
      (a as { type: string }).type,
    );
    expect(types).not.toContain(designsApi.util.invalidateTags.type);
  });

  it("NotificationReceived makes the bell ask the server for its unread count, instead of counting pushes", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["NotificationReceived"](); });

    expect(invalidatedNotificationTags(dispatchSpy)).toContain("NotificationUnreadCount");
    // Nothing is fetched to check the pushed row any more (that was the push counter): only invalidations.
    expect(dispatchedTypes(dispatchSpy).every((t) => t.endsWith("invalidateTags"))).toBe(true);
  });

  it("AppointmentCreated does NOT touch the bell's unread count", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["AppointmentCreated"](); });

    expect(invalidatedNotificationTags(dispatchSpy)).not.toContain("NotificationUnreadCount");
  });

  // ── Correct invalidation payload ─────────────────────────────────────────────

  it("DesignUploaded invalidates the [Design] tag specifically", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignUploaded"](); });

    const designInvalidations = dispatchSpy.mock.calls
      .map(([a]: [unknown]) => a as ReturnType<typeof designsApi.util.invalidateTags>)
      .filter((a: ReturnType<typeof designsApi.util.invalidateTags>) => a.type === designsApi.util.invalidateTags.type);

    expect(designInvalidations).toHaveLength(1);
    expect(designInvalidations[0].payload).toEqual(["Design"]);
  });

  it("AppointmentCreated invalidates the [Appointment] tag specifically", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["AppointmentCreated"](); });

    const apptInvalidations = dispatchSpy.mock.calls
      .map(([a]: [unknown]) => a as ReturnType<typeof appointmentsApi.util.invalidateTags>)
      .filter((a: ReturnType<typeof appointmentsApi.util.invalidateTags>) => a.type === appointmentsApi.util.invalidateTags.type);

    expect(apptInvalidations).toHaveLength(1);
    expect(apptInvalidations[0].payload).toEqual(["Appointment"]);
  });

  // ── RT3: designs, deposits, the dead event names ─────────────────────────────

  it("DesignReviewed (sent for an approval and for a change request) refreshes the Designs screens", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["DesignReviewed"](); });

    expect(invalidatedTags(dispatchSpy, designsApi.util.invalidateTags.type)).toEqual(["Design"]);
  });

  it("listens for no retired design event name (the server sends DesignReviewed only)", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });

    expect(Object.keys(eventHandlers)).not.toContain("DesignApproved");
    expect(Object.keys(eventHandlers)).not.toContain("DesignChangeRequested");
  });

  it("a new booking (AppointmentCreated) refreshes the appointment lists and the client lists (a guest booking creates the client)", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["AppointmentCreated"](); });

    expect(invalidatedTags(dispatchSpy, appointmentsApi.util.invalidateTags.type)).toEqual(["Appointment"]);
    expect(invalidatedTags(dispatchSpy, clientsApi.util.invalidateTags.type)).toEqual(["Client"]);
  });

  it.each(["AppointmentUpdated", "AppointmentArtistAssigned", "AppointmentCancelled"])(
    "%s leaves the client lists alone",
    async (event) => {
      renderSignalR(store, "studio-0001");
      await act(async () => { /* flush */ });
      dispatchSpy.mockClear();

      act(() => { eventHandlers[event](); });

      expect(dispatchedTypes(dispatchSpy)).not.toContain(clientsApi.util.invalidateTags.type);
    },
  );

  it("PaymentIntentCreated (a booking's card deposit) refreshes the payment lists", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers["PaymentIntentCreated"](); });

    expect(invalidatedTags(dispatchSpy, paymentsApi.util.invalidateTags.type)).toEqual(["Payment"]);
  });

  it.each(["DepositCaptured", "PaymentRefunded"])("%s refreshes the payment lists", async (event) => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });
    dispatchSpy.mockClear();

    act(() => { eventHandlers[event](); });

    expect(invalidatedTags(dispatchSpy, paymentsApi.util.invalidateTags.type)).toContain("Payment");
  });

  // RUN12: nothing has sent "PaymentAuthorized" since the Stripe Connect webhook went (#655).
  it("listens for no PaymentAuthorized event any more", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });

    const registered: string[] = mockOn.mock.calls.map((call: unknown[]) => String(call[0]));
    expect(registered).toContain("PaymentRefunded");
    expect(registered).not.toContain("PaymentAuthorized");
  });

  it.each(["AppointmentUpdated", "AppointmentArtistAssigned", "PaymentIntentCreated", "AppointmentCreated"])(
    "%s works with no payload (artists and clients get the name only)",
    async (event) => {
      renderSignalR(store, "studio-0001");
      await act(async () => { /* flush */ });

      expect(() => { act(() => { eventHandlers[event](); }); }).not.toThrow();
    },
  );

  // ── RT3: keeping the connection, and re-joining after a rolling deploy ──────
  // A rolling deploy stops the API pod a tab is connected to. SignalR reports "reconnecting", opens a
  // NEW connection on another pod (in no group), then reports "reconnected": the hook must join again.

  describe("with fake timers", () => {
    beforeEach(() => { vi.useFakeTimers(); });
    afterEach(() => { vi.useRealTimers(); });

    it("a rolling deploy: the connection drops, reconnects, and the tab re-joins its studio on every hub", async () => {
      renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });

      await act(async () => {
        for (const path of HUB_PATHS) hubs[path].reconnecting?.(new Error("pod stopped"));
        await vi.advanceTimersByTimeAsync(2_000);
      });
      await act(async () => {
        for (const path of HUB_PATHS) forceReconnect(path);
        await vi.advanceTimersByTimeAsync(0);
      });

      for (const path of HUB_PATHS) {
        expect(hubs[path].invokes).toEqual([
          ["JoinStudio", "studio-0001"],
          ["JoinStudio", "studio-0001"],
        ]);
      }
    });

    it("a first start that fails (the API was restarting) is tried again until it works, then joins", async () => {
      mockStart.mockRejectedValueOnce(new Error("503")).mockRejectedValueOnce(new Error("503"));
      renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });

      // Two of the three first starts failed; those hubs have not joined yet.
      const joinedAtOnce: number = HUB_PATHS.filter((p) => hubs[p].invokes.length === 1).length;
      expect(joinedAtOnce).toBe(1);

      // The retry waits about 2 seconds (with up to 20% spread).
      await act(async () => { await vi.advanceTimersByTimeAsync(2_500); });

      for (const path of HUB_PATHS) {
        expect(hubs[path].invokes).toEqual([["JoinStudio", "studio-0001"]]);
      }
    });

    it("a connection that closes for good is started again, re-joins and refetches what it missed", async () => {
      renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });
      dispatchSpy.mockClear();

      await act(async () => {
        hubs["/hubs/schedule"].closed?.(new Error("server closed the connection"));
        await vi.advanceTimersByTimeAsync(2_500);
      });

      expect(hubs["/hubs/schedule"].starts).toBe(2);
      expect(hubs["/hubs/schedule"].invokes).toEqual([
        ["JoinStudio", "studio-0001"],
        ["JoinStudio", "studio-0001"],
      ]);
      expect(dispatchedTypes(dispatchSpy)).toContain(appointmentsApi.util.invalidateTags.type);
    });

    it("stops retrying once the layout unmounts", async () => {
      mockStart.mockRejectedValue(new Error("503"));
      const { unmount } = renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });

      unmount();
      const startsAtUnmount: number = mockStart.mock.calls.length;
      await act(async () => { await vi.advanceTimersByTimeAsync(5 * 60_000); });

      expect(mockStart.mock.calls.length).toBe(startsAtUnmount);
      mockStart.mockReset();
      mockStart.mockResolvedValue(undefined);
    });

    // ── The quiet "Reconnecting…" notice ───────────────────────────────────────

    it("reports reconnecting only after 10 seconds without the connection, and clears on reconnect", async () => {
      const { result } = renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });
      expect(result.current.reconnecting).toBe(false);

      await act(async () => {
        hubs["/hubs/schedule"].reconnecting?.(new Error("network"));
        await vi.advanceTimersByTimeAsync(9_900);
      });
      expect(result.current.reconnecting).toBe(false);

      await act(async () => { await vi.advanceTimersByTimeAsync(200); });
      expect(result.current.reconnecting).toBe(true);

      await act(async () => {
        forceReconnect("/hubs/schedule");
        await vi.advanceTimersByTimeAsync(0);
      });
      expect(result.current.reconnecting).toBe(false);
    });

    it("a short drop (under 10 seconds) never reports reconnecting", async () => {
      const { result } = renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });

      await act(async () => {
        hubs["/hubs/design"].reconnecting?.(new Error("pod stopped"));
        await vi.advanceTimersByTimeAsync(3_000);
        forceReconnect("/hubs/design");
        await vi.advanceTimersByTimeAsync(20_000);
      });

      expect(result.current.reconnecting).toBe(false);
    });

    it("stays reconnecting while any hub is still down", async () => {
      const { result } = renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(0); });

      await act(async () => {
        hubs["/hubs/schedule"].reconnecting?.(new Error("network"));
        hubs["/hubs/notification"].reconnecting?.(new Error("network"));
        await vi.advanceTimersByTimeAsync(10_000);
      });
      await act(async () => {
        forceReconnect("/hubs/schedule");
        await vi.advanceTimersByTimeAsync(0);
      });
      expect(result.current.reconnecting).toBe(true);

      await act(async () => {
        forceReconnect("/hubs/notification");
        await vi.advanceTimersByTimeAsync(0);
      });
      expect(result.current.reconnecting).toBe(false);
    });

    it("a first start that keeps failing also reports reconnecting after 10 seconds", async () => {
      mockStart.mockRejectedValue(new Error("503"));
      const { result } = renderSignalR(store, "studio-0001");
      await act(async () => { await vi.advanceTimersByTimeAsync(10_000); });

      expect(result.current.reconnecting).toBe(true);
      mockStart.mockReset();
      mockStart.mockResolvedValue(undefined);
    });
  });
});
