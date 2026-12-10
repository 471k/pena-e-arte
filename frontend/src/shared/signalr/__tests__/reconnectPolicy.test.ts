import { describe, expect, it } from "vitest";
import type { RetryContext } from "@microsoft/signalr";
import {
  RECONNECT_DELAYS_MS,
  RECONNECT_MAX_DELAY_MS,
  createForeverRetryPolicy,
  reconnectDelayMs,
} from "../reconnectPolicy";

function context(previousRetryCount: number): RetryContext {
  return { previousRetryCount, elapsedMilliseconds: previousRetryCount * 30_000, retryReason: new Error("closed") };
}

const MIDDLE = () => 0.5; // no spread
const LOWEST = () => 0;   // -20%
const HIGHEST = () => 0.999999; // +20%

describe("reconnect policy (RT3)", () => {
  it("starts like SignalR's built-in policy: at once, then 2, 10 and 30 seconds", () => {
    expect([0, 1, 2, 3].map((n) => reconnectDelayMs(n, MIDDLE))).toEqual([0, 2_000, 10_000, 30_000]);
    expect(RECONNECT_DELAYS_MS).toEqual([0, 2_000, 10_000, 30_000]);
  });

  it("then keeps trying once a minute instead of giving up after the fourth attempt", () => {
    for (const attempt of [4, 5, 10, 100, 10_000]) {
      expect(reconnectDelayMs(attempt, MIDDLE)).toBe(RECONNECT_MAX_DELAY_MS);
    }
  });

  it("never waits more than 60 seconds, whatever the spread", () => {
    for (const random of [LOWEST, MIDDLE, HIGHEST]) {
      for (let attempt = 0; attempt < 50; attempt++) {
        expect(reconnectDelayMs(attempt, random)).toBeLessThanOrEqual(60_000);
      }
    }
  });

  it("spreads each wait by up to 20% so the tabs of a stopped pod do not all come back in the same second", () => {
    expect(reconnectDelayMs(2, LOWEST)).toBe(8_000);
    expect(reconnectDelayMs(2, HIGHEST)).toBe(12_000);
    expect(reconnectDelayMs(10, LOWEST)).toBe(48_000);
    expect(reconnectDelayMs(10, HIGHEST)).toBe(60_000);
  });

  it("the first retry is immediate, with no spread", () => {
    expect(reconnectDelayMs(0, HIGHEST)).toBe(0);
  });

  it("the policy object never returns null, so SignalR never stops reconnecting", () => {
    const policy = createForeverRetryPolicy(MIDDLE);
    for (let attempt = 0; attempt < 1_000; attempt++) {
      const delay: number | null = policy.nextRetryDelayInMilliseconds(context(attempt));
      expect(delay).not.toBeNull();
    }
    expect(policy.nextRetryDelayInMilliseconds(context(4))).toBe(60_000);
  });
});
