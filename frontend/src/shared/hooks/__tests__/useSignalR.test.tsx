import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { renderHook, act, cleanup } from "@testing-library/react";
import { Provider } from "react-redux";
import { configureStore, type EnhancedStore } from "@reduxjs/toolkit";
import React from "react";

import authReducer from "@/features/auth/authSlice";
import { Role } from "@/shared/types/roles";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { designsApi } from "@/features/designs/designsApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { useSignalR } from "../useSignalR";

// ── SignalR mock ───────────────────────────────────────────────────────────────
// vi.mock is hoisted above imports by Vitest's static analysis, so variables
// defined with vi.hoisted() are guaranteed to exist when the factory runs.

const { mockOn, mockStart, mockInvoke, mockStop, eventHandlers, hubs } = vi.hoisted(() => {
  const eventHandlers: Record<string, () => void> = {};
  // One entry per hub path ("/hubs/schedule", ...), replaced each time the hook builds a new
  // connection: the callback the hook gave onreconnected, and every invoke made on that connection.
  const hubs: Record<string, { reconnected?: (connectionId?: string) => void; invokes: unknown[][] }> = {};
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
    this.withUrl               = vi.fn((url: string) => {
      path = url.slice(url.indexOf("/hubs/"));
      return this;
    });
    this.withAutomaticReconnect = vi.fn().mockReturnValue(this);
    this.configureLogging      = vi.fn().mockReturnValue(this);
    this.build                 = vi.fn(() => {
      const hub: { reconnected?: (connectionId?: string) => void; invokes: unknown[][] } = { invokes: [] };
      hubs[path] = hub;
      return {
        on:            mockOn,
        onreconnected: (callback: (connectionId?: string) => void) => { hub.reconnected = callback; },
        start:         mockStart,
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
    mockStart.mockClear();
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

  it("a reconnect does not add to the unread notification count", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush connection start */ });

    await act(async () => {
      for (const path of HUB_PATHS) forceReconnect(path);
    });

    expect(store.getState().notifications.unreadCount).toBe(0);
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

  it("NotificationReceived increments the unread notification count", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });

    expect(store.getState().notifications.unreadCount).toBe(0);

    act(() => { eventHandlers["NotificationReceived"](); });

    expect(store.getState().notifications.unreadCount).toBe(1);
  });

  it("NotificationReceived increments the unread count once per event", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });

    act(() => {
      eventHandlers["NotificationReceived"]();
      eventHandlers["NotificationReceived"]();
      eventHandlers["NotificationReceived"]();
    });

    expect(store.getState().notifications.unreadCount).toBe(3);
  });

  it("AppointmentCreated does NOT increment the unread notification count", async () => {
    renderSignalR(store, "studio-0001");
    await act(async () => { /* flush */ });

    act(() => { eventHandlers["AppointmentCreated"](); });

    expect(store.getState().notifications.unreadCount).toBe(0);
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
});
