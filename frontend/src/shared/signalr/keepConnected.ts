import type { HubConnection } from "@microsoft/signalr";
import { reconnectDelayMs } from "./reconnectPolicy";

export interface KeepConnectedHandlers {
  /**
   * The connection is open: after the first start (`again` false), or after a reconnect or a restart (`again`
   * true), when the connection is a new one that is in no group and events sent meanwhile are gone. The promise
   * it returns is awaited before `stop()` stops the connection; its failure is swallowed.
   */
  onConnected: (again: boolean) => Promise<unknown> | void;
  /** The connection is down (a start failed, it is reconnecting, or it closed) or up again. */
  onStatus?: (up: boolean) => void;
}

export interface KeptConnection {
  /** Stops trying, waits for an attempt in flight to settle (stopping mid-handshake logs a spurious error), then stops. */
  stop: () => Promise<void>;
}

/**
 * Starts a hub connection and keeps it open for as long as the caller wants it (RT3).
 *
 * `withAutomaticReconnect` (with the forever policy of reconnectPolicy.ts) covers a connection that was open and
 * dropped. Two cases it does not cover are handled here with the same waits: the FIRST start failing (the tab
 * opened while the API was restarting for a deploy), and the connection closing for good (the server closed it
 * without allowing a reconnect). Before RT3 both left the tab without live updates until a reload.
 */
export function keepConnected(
  connection: HubConnection,
  handlers: KeepConnectedHandlers,
  random: () => number = Math.random,
): KeptConnection {
  let stopped = false;
  let timer: ReturnType<typeof setTimeout> | undefined;
  let inFlight: Promise<void> = Promise.resolve();
  let everConnected = false;

  function connected(): Promise<void> {
    const again: boolean = everConnected;
    everConnected = true;
    handlers.onStatus?.(true);
    return Promise.resolve()
      .then(() => handlers.onConnected(again))
      .then(() => undefined, () => undefined);
  }

  function attempt(failures: number): void {
    inFlight = connection.start().then(
      () => (stopped ? undefined : connected()),
      () => {
        if (stopped) return;
        handlers.onStatus?.(false);
        // The first retry waits 2 seconds, not 0: the start that just failed was the immediate try.
        timer = setTimeout(() => {
          timer = undefined;
          attempt(failures + 1);
        }, reconnectDelayMs(failures + 1, random));
      },
    );
  }

  connection.onreconnecting(() => {
    if (!stopped) handlers.onStatus?.(false);
  });

  connection.onreconnected(() => {
    if (stopped) return;
    inFlight = connected();
  });

  connection.onclose(() => {
    if (stopped) return;
    handlers.onStatus?.(false);
    timer = setTimeout(() => {
      timer = undefined;
      attempt(0);
    }, reconnectDelayMs(1, random));
  });

  attempt(0);

  return {
    stop: () => {
      stopped = true;
      if (timer !== undefined) clearTimeout(timer);
      return inFlight.finally(() => connection.stop()).then(() => undefined, () => undefined);
    },
  };
}
