import type { IRetryPolicy, RetryContext } from "@microsoft/signalr";

/**
 * How long to wait before each reconnect attempt (RT3).
 *
 * SignalR's built-in policy waits 0, 2, 10 and 30 seconds and then gives up for good (about 42 seconds): a tab
 * that slept through an API deploy, or a laptop that lost Wi-Fi for a minute, stayed offline until a reload. This
 * policy starts the same way and then keeps trying forever, once a minute (the cap).
 *
 * After the first attempt each wait is spread by up to 20% either way, so that when an API pod restarts, the
 * tabs it held do not all knock on the next pod in the same second.
 */
export const RECONNECT_DELAYS_MS: readonly number[] = [0, 2_000, 10_000, 30_000];
export const RECONNECT_MAX_DELAY_MS = 60_000;
const JITTER = 0.2;

export function reconnectDelayMs(previousRetryCount: number, random: () => number = Math.random): number {
  const base: number = previousRetryCount < RECONNECT_DELAYS_MS.length
    ? RECONNECT_DELAYS_MS[previousRetryCount]
    : RECONNECT_MAX_DELAY_MS;
  if (base === 0) return 0;

  const spread: number = base * JITTER * (random() * 2 - 1);
  return Math.min(RECONNECT_MAX_DELAY_MS, Math.round(base + spread));
}

/** The policy object for `withAutomaticReconnect`. It never returns null, so SignalR never stops trying. */
export function createForeverRetryPolicy(random: () => number = Math.random): IRetryPolicy {
  return {
    nextRetryDelayInMilliseconds(retryContext: RetryContext): number {
      return reconnectDelayMs(retryContext.previousRetryCount, random);
    },
  };
}
