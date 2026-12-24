import { readFileSync } from "node:fs";
import { describe, expect, it } from "vitest";
import { manualPaymentPeriod } from "../manualPaymentPeriod";
import { NO_PLAN, paymentAction, planOf, type CurrentPlan } from "../components/subscriptionKnowledge";

interface Case {
  name: string; status: string | null; billedBy: "Cash" | null; periodEnd: string | null; plan: "same" | "other";
  paidPlan: boolean; paidAt: string; renewal: boolean; start: string; end: string;
}

// The server's own cases (ManualPaymentPeriodTests.cs reads the same file), so the form shows the date that is saved.
const CASES = JSON.parse(readFileSync("../tests/Shared/manual-payment-periods.json", "utf8")) as Case[];

describe("manualPaymentPeriod", () => {
  it("has cases to follow", () => expect(CASES.length).toBeGreaterThan(10));

  it.each(CASES)("$name", (c) => {
    const current: CurrentPlan = c.status === null ? NO_PLAN : {
      status: c.status, billedBy: c.billedBy, planId: c.plan === "same" ? "plan-a" : "plan-b", planName: "Any",
      periodEnd: c.periodEnd,
    };
    const month = manualPaymentPeriod(current, { id: "plan-a", isPaid: c.paidPlan }, new Date(c.paidAt));
    expect({ renewal: month.renewal, start: month.start.getTime(), end: month.end.getTime() })
      .toEqual({ renewal: c.renewal, start: Date.parse(c.start), end: Date.parse(c.end) });
  });
});

describe("paymentAction: which button a studio gets", () => {
  it.each([
    ["NoSubscription", null, "Activate"],
    ["Trialing", null, "Activate"],
    ["Active", null, "Activate"], // on Free
    ["GracePeriod", null, "Activate"],
    ["Cancelled", null, "Activate"],
    ["Active", "Cash", "Record payment"],
    ["PastDue", "Cash", "Record payment"],
    ["Active", "Pok", null], // POK would go on charging the card
    ["PastDue", "Pok", null],
    ["Unknown", null, null],
  ] as const)("%s, billed by %s: %s", (status, billedBy, expected) => {
    expect(paymentAction({ ...NO_PLAN, status, billedBy })).toBe(expected);
  });

  it("without a subscription there is no period end to send, whatever date the list carries", () => {
    expect(planOf({ status: "NoSubscription", planName: null, currentPeriodEnd: "0001-01-01T00:00:00Z" })).toEqual(NO_PLAN);
  });
});
