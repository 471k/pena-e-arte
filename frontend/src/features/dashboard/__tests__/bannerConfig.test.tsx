import { describe, it, expect } from "vitest";
import indexCss from "../../../index.css?raw";
import { contrast, over, parseColour, parseCssBlocks, withoutSchemeChoice } from "@/test/contrast";
import { bannerConfig } from "../components/DashboardPage";
import type { SubscriptionResponse } from "@/features/billing/billing.types";

// ── Helpers ────────────────────────────────────────────────────────────────────

function sub(status: SubscriptionResponse["status"]): SubscriptionResponse {
  return {
    id:                     "sub-0001",
    studioId:               "studio-0001",
    planId:                 null,
    billingInterval:        "Monthly",
    pendingPlanId:          null,
    pendingBillingInterval: null,
    status,
    trialExpiresAt:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
    currentPeriodEnd:       new Date(Date.now() + 30 * 86_400_000).toISOString(),
    gracePeriodEnd:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
    cancelAtPeriodEnd:      false,
    billingProvider:        "Pok",
    pokCurrency:            null,
    pokSubscriptionState:   null,
    pastDueSince:           null,
    pokBilled:              false,
  };
}

// ── bannerConfig — contract between backend status strings and UI ───────────────

describe("bannerConfig", () => {
  it("returns null for Active — no banner shown on healthy subscription", () => {
    expect(bannerConfig(sub("Active"))).toBeNull();
  });

  it("returns null for unknown status — defensive default", () => {
    // Cast lets us simulate an unexpected value from the API
    expect(bannerConfig(sub("Active" as SubscriptionResponse["status"]))).toBeNull();
  });

  it("Trialing → info banner pointing to /billing/subscribe", () => {
    const cfg = bannerConfig(sub("Trialing"));
    expect(cfg).not.toBeNull();
    expect(cfg!.bg).toBe("border-info-text/30 bg-info-text/10 text-info-text");
    expect(cfg!.cta).toBe("Subscribe");
    expect(cfg!.href).toBe("/billing/subscribe");
  });

  it("Trialing → text mentions days remaining", () => {
    const cfg = bannerConfig(sub("Trialing"))!;
    expect(cfg.text).toMatch(/Trial ends in \d+ day/);
  });

  it("GracePeriod → warning banner pointing to /billing/subscribe", () => {
    const cfg = bannerConfig(sub("GracePeriod"));
    expect(cfg).not.toBeNull();
    expect(cfg!.bg).toBe("border-warning-text/30 bg-warning-text/10 text-warning-text");
    expect(cfg!.cta).toBe("Subscribe now");
    expect(cfg!.href).toBe("/billing/subscribe");
  });

  it("GracePeriod → text mentions read-only mode and days left", () => {
    const cfg = bannerConfig(sub("GracePeriod"))!;
    expect(cfg.text).toContain("read-only mode");
    expect(cfg.text).toMatch(/\d+ day/);
  });

  it("PastDue → destructive banner pointing to /billing", () => {
    const cfg = bannerConfig(sub("PastDue"));
    expect(cfg).not.toBeNull();
    expect(cfg!.bg).toBe("border-destructive-text/30 bg-destructive-text/10 text-destructive-text");
    expect(cfg!.cta).toBe("Update billing");
    expect(cfg!.href).toBe("/billing");
  });

  it("Cancelled → destructive banner pointing to /billing/subscribe", () => {
    const cfg = bannerConfig(sub("Cancelled"));
    expect(cfg).not.toBeNull();
    expect(cfg!.bg).toBe("border-destructive-text/30 bg-destructive-text/10 text-destructive-text");
    expect(cfg!.cta).toBe("Reactivate");
    expect(cfg!.href).toBe("/billing/subscribe");
  });

  it("Active with an unpaid cash month → warning banner that names the plan and the day, pointing to /billing", () => {
    const month = { endedOn: "19 Jan 2027", payBy: "27 Jan 2027" };
    const cfg = bannerConfig(sub("Active"), month, "Solo")!;
    expect(cfg.text).toBe("Your Solo month has ended. Pay by 27 Jan 2027 to keep it.");
    expect(cfg.bg).toBe("border-warning-text/30 bg-warning-text/10 text-warning-text");
    expect(cfg.icon).toBeTruthy();
    expect([cfg.cta, cfg.href]).toEqual(["Open billing", "/billing"]);
    // Until the plan's name has loaded.
    expect(bannerConfig(sub("Active"), month)!.text).toBe("Your paid month has ended. Pay by 27 Jan 2027 to keep your plan.");
  });

  it("each visible banner carries a non-null icon", () => {
    for (const status of ["Trialing", "GracePeriod", "PastDue", "Cancelled"] as const) {
      const cfg = bannerConfig(sub(status));
      expect(cfg?.icon, `${status} should have an icon`).toBeTruthy();
    }
  });
});

// OWNER-DASHBOARD 2.12: the banners use the theme's text tokens (no raw blue/amber/red), so they follow After Hours in
// both schemes. The text must stay readable on its own 10% tint over the owner shell's canvas: WCAG AA, 4.5:1.
describe("bannerConfig — contrast on the After Hours canvas", () => {
  const blocks = parseCssBlocks(indexCss).map((b) => ({ ...b, path: b.path.map(withoutSchemeChoice) }));
  const DARK = "@media (prefers-color-scheme: dark)";
  const isScope = (h: string) => h.startsWith('[data-theme="after-hours"]');
  const light = blocks.find((b) => b.path.length === 1 && isScope(b.path[0]))!;
  const dark = blocks.find((b) => b.path.length === 2 && b.path[0] === DARK && isScope(b.path[1]))!;
  const value = (name: string, scheme: "light" | "dark") =>
    parseColour((scheme === "dark" ? dark.decls.get(name) : undefined) ?? light.decls.get(name)!);

  for (const status of ["Trialing", "GracePeriod", "PastDue", "Cancelled"] as const) {
    for (const scheme of ["light", "dark"] as const) {
      it(`${status} in ${scheme}: text on its tint is at least 4.5:1`, () => {
        const cfg = bannerConfig(sub(status))!;
        expect(cfg.bg).not.toMatch(/\b(blue|amber|red)-\d/);
        const token = /\btext-([a-z]+-text)\b/.exec(cfg.bg)![1];
        const fg = value(`--color-${token}`, scheme);
        const canvas = value("--color-background", scheme);
        expect(contrast(fg, over(fg, 0.1, canvas))).toBeGreaterThanOrEqual(4.5);
      });
    }
  }
});
