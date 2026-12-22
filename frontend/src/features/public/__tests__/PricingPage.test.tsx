import { describe, it, expect, vi, beforeEach, afterEach } from "vitest";
import { render, screen, cleanup, within, fireEvent, act } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import userEvent from "@testing-library/user-event";

import authReducer from "@/features/auth/authSlice";
import { PricingPage } from "@/features/public/components/PricingPage";
import type { PublicPlanResponse } from "@/features/public/publicApi";
import { CANCEL_EXPORT_HELP_HREF } from "@/features/public/pricingCopy";
import { HELP_ARTICLES } from "@/features/help/helpContent";
// `?raw` (declared by vite/client): the served manual's text, as src/features/help/__tests__/planNamesInDocs.test.ts reads it.
import userManualHtml from "../../../../public/user-manual/index.html?raw";

// The pricing page redesign (LP2, 2026-12-04). Fixture plans only: the page types no plan name, price or limit
// (the one exception, the A2 chip's plan name, is asserted below).

// The pricing page's own sources, as text (`?raw`), to pin what they import.
const pricingSources = import.meta.glob<string>(
  ["../components/PricingPage.tsx", "../components/pricing/*.{ts,tsx}"],
  { query: "?raw", import: "default", eager: true },
);

const mockUseGetPublicPlansQuery = vi.fn();

vi.mock("@/features/public/publicApi", async (importOriginal) => {
  const actual = await importOriginal<typeof import("@/features/public/publicApi")>();
  return {
    ...actual,
    useGetPublicPlansQuery: (...args: unknown[]) => mockUseGetPublicPlansQuery(...args),
  };
});

const BASE = {
  currency: "ALL",
  allowBrandingRemoval: false,
  allowMarketingCampaigns: false,
  allowApiAccess: false,
  maxLocations: null,
} as const;

const FREE: PublicPlanResponse = {
  ...BASE,
  name: "Free",
  prices: [{ interval: "Monthly", price: 0 }],
  yearlyMonthsFree: null,
  maxArtists: 1,
  maxAppointmentsPerMonth: 20,
  maxNotificationsPerMonth: 40,
  maxStorageGb: 1,
};
const SOLO: PublicPlanResponse = {
  ...BASE,
  name: "Solo",
  prices: [{ interval: "Monthly", price: 2000 }, { interval: "Yearly", price: 20000 }],
  yearlyMonthsFree: 2,
  maxArtists: 1,
  maxAppointmentsPerMonth: null,
  maxNotificationsPerMonth: 150,
  maxStorageGb: 5,
};
const STUDIO: PublicPlanResponse = {
  ...BASE,
  name: "Studio",
  prices: [{ interval: "Monthly", price: 4500 }, { interval: "Yearly", price: 45000 }],
  yearlyMonthsFree: 2,
  allowBrandingRemoval: true,
  allowMarketingCampaigns: true,
  maxArtists: 5,
  maxAppointmentsPerMonth: null,
  maxNotificationsPerMonth: 600,
  maxStorageGb: 20,
};
const STUDIO_PLUS: PublicPlanResponse = {
  ...BASE,
  name: "Studio Plus",
  prices: [{ interval: "Monthly", price: 9000 }, { interval: "Yearly", price: 90000 }],
  yearlyMonthsFree: 2,
  allowBrandingRemoval: true,
  allowMarketingCampaigns: true,
  allowApiAccess: true,
  maxArtists: null,
  maxAppointmentsPerMonth: null,
  maxNotificationsPerMonth: 2000,
  maxStorageGb: 100,
  maxLocations: 3,
};
const ALL_PLANS: PublicPlanResponse[] = [FREE, SOLO, STUDIO, STUDIO_PLUS];

function loaded(data: PublicPlanResponse[]) {
  mockUseGetPublicPlansQuery.mockReturnValue({ data, isLoading: false, isError: false });
}

function renderPage() {
  const store = configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <PricingPage />
      </MemoryRouter>
    </Provider>,
  );
}

function card(name: string): HTMLElement {
  return screen.getByRole("heading", { level: 2, name }).closest("section") as HTMLElement;
}

describe("PricingPage: states kept from before", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  it("shows four busy skeleton cards while the plans load", () => {
    mockUseGetPublicPlansQuery.mockReturnValue({ data: undefined, isLoading: true, isError: false });
    renderPage();
    const loading = screen.getByLabelText(/loading pricing/i);
    expect(loading).toHaveAttribute("aria-busy", "true");
    expect(loading.children).toHaveLength(4);
    expect(loading).toHaveClass("md:grid-cols-2", "xl:grid-cols-4");
    expect(screen.queryByRole("heading", { level: 2 })).not.toBeInTheDocument();
  });

  it("shows a friendly message with a contact link when the request fails", () => {
    mockUseGetPublicPlansQuery.mockReturnValue({ data: undefined, isLoading: false, isError: true });
    renderPage();
    expect(screen.getByText(/pricing is temporarily unavailable/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /contact us/i })).toHaveAttribute("href", "/contact");
  });

  it("shows an empty state, not an error, when no plans are configured", () => {
    loaded([]);
    renderPage();
    expect(screen.getByText(/pricing is being finalized/i)).toBeInTheDocument();
    expect(screen.queryByText(/temporarily unavailable/i)).not.toBeInTheDocument();
  });

  it("calls the plans query with no arguments and sets its document title", () => {
    loaded([]);
    renderPage();
    expect(mockUseGetPublicPlansQuery).toHaveBeenCalledWith();
    expect(document.title).toBe("Pricing — TattooOS");
  });

  it("offers a way to start the free trial", () => {
    loaded([]);
    renderPage();
    // In the page itself: the header for studios has one too (22 Dec 2026).
    expect(within(screen.getByRole("main")).getByRole("link", { name: "Start your free trial" })).toHaveAttribute("href", "/register");
  });
});

describe("PricingPage: layout and billing switch (LP2 phase 1)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  it("selects Monthly by default and shows monthly prices", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(screen.getByRole("radio", { name: /monthly/i })).toBeChecked();
    expect(screen.getByRole("radio", { name: /annual/i })).not.toBeChecked();
    expect(within(card("Solo")).getByText(/ALL\s2,000/)).toBeInTheDocument();
    expect(within(card("Solo")).getByText("/ month")).toBeInTheDocument();
  });

  it("shows the floored yearly saving on the Annual option (2 months free = 16.67% -> 16%)", () => {
    loaded(ALL_PLANS);
    renderPage();
    const group = screen.getByRole("radiogroup", { name: "Billing period" });
    expect(within(group).getByRole("radio", { name: /annual.*save up to 16%/i })).toBeInTheDocument();
  });

  it("shows no saving when yearlyMonthsFree is null", () => {
    loaded([FREE, ...[SOLO, STUDIO, STUDIO_PLUS].map((p) => ({ ...p, yearlyMonthsFree: null }))]);
    renderPage();
    expect(screen.getByRole("radio", { name: /annual/i })).toBeInTheDocument();
    expect(screen.queryByText(/save up to/i)).not.toBeInTheDocument();
  });

  it("switching to Annual shows every card per month, billed yearly, with the yearly total and a saving badge", () => {
    loaded(ALL_PLANS);
    renderPage();
    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    expect(screen.getByRole("radio", { name: /annual/i })).toBeChecked();
    for (const [plan, perMonth, total] of [
      [SOLO, /ALL\s1,666/, /ALL\s20,000 a year/],
      [STUDIO, /ALL\s3,750/, /ALL\s45,000 a year/],
      [STUDIO_PLUS, /ALL\s7,500/, /ALL\s90,000 a year/],
    ] as const) {
      const c = card(plan.name);
      expect(within(c).getByText(perMonth)).toBeInTheDocument();
      expect(within(c).getByText("/mo, billed yearly")).toBeInTheDocument();
      expect(within(c).getByText(total)).toBeInTheDocument();
      expect(within(c).getByRole("link", { name: /save 16%/i })).toHaveAttribute("href", "/register");
    }
  });

  it("renders the Free card, then the three paid cards in API order, each linking to /register", () => {
    loaded(ALL_PLANS);
    renderPage();
    const names = screen.getAllByRole("link", { name: /^choose /i }).map((a) => a.textContent);
    expect(names).toEqual(["Choose Free", "Choose Solo", "Choose Studio", "Choose Studio Plus"]);
    for (const link of screen.getAllByRole("link", { name: /^choose /i })) expect(link).toHaveAttribute("href", "/register");
  });

  it("puts the 'Best for most studios' chip only on the plan named Studio", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(screen.getAllByText("Best for most studios")).toHaveLength(1);
    expect(within(card("Studio")).getByText("Best for most studios")).toBeInTheDocument();
  });

  it("shows no chip when no plan is named Studio", () => {
    loaded([FREE, SOLO, { ...STUDIO_PLUS, name: "Premium" }]);
    renderPage();
    expect(screen.queryByText("Best for most studios")).not.toBeInTheDocument();
  });

  it("gives every card the same included rows in the same order, with the right ✓ / ✗", () => {
    loaded(ALL_PLANS);
    renderPage();
    const rowsOf = (name: string) =>
      within(card(name))
        .getAllByRole("listitem")
        .filter((li) => li.querySelector('[aria-label="Included"], [aria-label="Not included"]'))
        .map((li) => [li.textContent, li.querySelector("[aria-label]")!.getAttribute("aria-label")]);
    expect(rowsOf("Solo")).toEqual([
      ["No TattooOS branding", "Not included"],
      ["Email campaigns", "Not included"],
      ["API and webhooks", "Not included"],
      ["File storage: 5 GB", "Included"],
      ["Locations: Unlimited", "Included"],
    ]);
    expect(rowsOf("Studio Plus")).toEqual([
      ["No TattooOS branding", "Included"],
      ["Email campaigns", "Included"],
      ["API and webhooks", "Included"],
      ["File storage: 100 GB", "Included"],
      ["Locations: 3", "Included"],
    ]);
    expect(rowsOf("Studio").map((r) => r[0]!.split(":")[0])).toEqual(rowsOf("Solo").map((r) => r[0]!.split(":")[0]));
  });

  it("leads each card with artists, then reminders a month (no SMS field yet), then appointments", () => {
    loaded(ALL_PLANS);
    renderPage();
    const allowances = within(card("Studio")).getByRole("list", { name: "Studio allowances" });
    expect(within(allowances).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "5 artists",
      "600 reminders a month",
      "Unlimited appointments",
    ]);
    const plus = within(card("Studio Plus")).getByRole("list", { name: "Studio Plus allowances" });
    expect(within(plus).getAllByRole("listitem")[0]).toHaveTextContent("Unlimited artists");
  });

  it("labels the line SMS reminders once the API sends maxSmsPerMonth", () => {
    loaded([FREE, { ...STUDIO, maxSmsPerMonth: 250 }]);
    renderPage();
    expect(within(card("Studio")).getByText("250 SMS reminders a month")).toBeInTheDocument();
  });

  it("has the trial card on top, with its CTA to /register", () => {
    loaded(ALL_PLANS);
    renderPage();
    const trial = card("14 days free. No card needed.");
    expect(within(trial).getByRole("link", { name: "Start your free trial" })).toHaveAttribute("href", "/register");
    const h2s = screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);
    expect(h2s[0]).toBe("14 days free. No card needed.");
  });

  it("links the small print's refund rule to the Terms", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(within(screen.getByRole("main")).getByRole("link", { name: "Studio Terms" })).toHaveAttribute("href", "/terms");
  });

  it("uses no raw violet classes", () => {
    loaded(ALL_PLANS);
    const { container } = renderPage();
    for (const el of Array.from(container.querySelectorAll("main *"))) {
      expect(el.getAttribute("class") ?? "").not.toMatch(/violet-/);
    }
  });

  it("no longer imports planHighlights (W2's file; the ✓ / ✗ rows replace its bullets)", () => {
    expect(Object.keys(pricingSources).length).toBeGreaterThanOrEqual(6);
    for (const [path, source] of Object.entries(pricingSources)) {
      expect(source, path).not.toMatch(/planHighlights/);
    }
  });
});

describe("PricingPage: the Free plan is a card like the others (FC1, 19 Dec 2026)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  /** What GET /public/plans sends for Free today: no SMS in the plan. */
  const FREE_LIVE: PublicPlanResponse = { ...FREE, maxSmsPerMonth: 0 };
  const PRICE_NOTE = "No card, no time limit";

  const planNames = (): (string | null)[] =>
    screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent).filter((t) => !/days free/.test(t ?? ""));
  const gridOf = (name: string): HTMLElement => card(name).parentElement as HTMLElement;
  const textOf = (el: Element): string => (el.textContent ?? "").replace(/\u00a0/g, " ");

  it("comes first, even when the API sends it last, and the paid plans keep the API's order", () => {
    loaded([SOLO, STUDIO, STUDIO_PLUS, FREE_LIVE]);
    renderPage();
    expect(planNames()).toEqual(["Free", "Solo", "Studio", "Studio Plus"]);
  });

  it("shows its tagline, price, note, allowances, button and the same included rows", () => {
    loaded([FREE_LIVE, SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    const free = card("Free");
    expect(within(free).getByText("For getting started, or working alone")).toBeInTheDocument();
    expect(within(free).getByText(/ALL\s0/)).toBeInTheDocument();
    expect(within(free).getByText("/ month")).toBeInTheDocument();
    expect(within(free).getByText(PRICE_NOTE)).toBeInTheDocument();
    const allowances = within(free).getByRole("list", { name: "Free allowances" });
    expect(within(allowances).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "1 artist", "Email reminders only", "20 appointments a month",
    ]);
    const button = within(free).getByRole("link", { name: "Choose Free" });
    expect(button).toHaveAttribute("href", "/register");
    expect(button.className).toBe(within(card("Solo")).getByRole("link", { name: "Choose Solo" }).className);
    const rows = within(free).getAllByRole("listitem")
      .filter((li) => li.querySelector('[aria-label="Included"], [aria-label="Not included"]'))
      .map((li) => [li.textContent, li.querySelector("[aria-label]")!.getAttribute("aria-label")]);
    expect(rows).toEqual([
      ["No TattooOS branding", "Not included"],
      ["Email campaigns", "Not included"],
      ["API and webhooks", "Not included"],
      ["File storage: 1 GB", "Included"],
      ["Locations: Unlimited", "Included"],
    ]);
  });

  it("takes its currency from the API", () => {
    loaded([{ ...FREE_LIVE, currency: "EUR" }, SOLO]);
    renderPage();
    expect(within(card("Free")).getByText(/€/)).toBeInTheDocument();
    expect(within(card("Free")).queryByText(/ALL/)).not.toBeInTheDocument();
  });

  it("is the same on Annual: no 'Billed monthly only', no yearly wording, no saving badge", () => {
    loaded([FREE_LIVE, SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    const monthly = textOf(card("Free"));
    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    expect(within(card("Solo")).getByText("/mo, billed yearly")).toBeInTheDocument(); // the switch did change the page
    expect(textOf(card("Free"))).toBe(monthly);
    expect(monthly).not.toMatch(/billed|a year|save/i);
    expect(within(card("Free")).getByRole("link")).toHaveTextContent(/^Choose Free$/);
  });

  it("shows no saving badge even if the API sent a yearly price of zero", () => {
    loaded([{ ...FREE_LIVE, prices: [{ interval: "Monthly", price: 0 }, { interval: "Yearly", price: 0 }], yearlyMonthsFree: 2 }, SOLO]);
    renderPage();
    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    expect(within(card("Solo")).getByText("Save 16%")).toBeInTheDocument();
    expect(within(card("Free")).getByRole("link")).toHaveTextContent(/^Choose Free$/);
    expect(within(card("Free")).getByText(PRICE_NOTE)).toBeInTheDocument();
  });

  it("carries nothing of the launch offer, even if the API sent one for it", () => {
    const offer = { percentOff: 80, endsAtUtc: "2099-01-31T22:30:00Z", prices: [{ interval: "Monthly", price: 333 }] };
    loaded([{ ...FREE_LIVE, offer }, { ...SOLO, offer }, STUDIO]);
    renderPage();
    expect(within(card("Solo")).getByText("-80%")).toBeInTheDocument();
    const free = card("Free");
    expect(within(free).queryByText(/-80%/)).not.toBeInTheDocument();
    expect(free.querySelector("s")).toBeNull();
    expect(within(free).queryByTestId("offer-standard-price")).not.toBeInTheDocument();
    expect(within(free).getByText(/ALL\s0/)).toBeInTheDocument();
  });

  it("never gets the recommended chip, even if a zero-price plan is named Studio", () => {
    loaded([FREE_LIVE, SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    expect(screen.getAllByText("Best for most studios")).toHaveLength(1);
    expect(within(card("Studio")).getByText("Best for most studios")).toBeInTheDocument();
    cleanup();

    loaded([{ ...FREE_LIVE, name: "Studio" }, SOLO]);
    renderPage();
    expect(card("Studio")).toBeInTheDocument();
    expect(screen.queryByText("Best for most studios")).not.toBeInTheDocument();
  });

  it("replaces the old line under the trial card", () => {
    loaded([FREE_LIVE, SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    expect(card("Free")).toBeInTheDocument();
    expect(screen.queryByText(/stay on free/i)).not.toBeInTheDocument();
  });

  it("with Free there are four cards, 2 x 2 from md and four across from xl", () => {
    loaded([FREE_LIVE, SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    expect(gridOf("Free").children).toHaveLength(4);
    expect(gridOf("Free")).toHaveClass("md:grid-cols-2", "xl:grid-cols-4");
  });

  it("with no zero-price plan there are three cards, three across, and no empty slot", () => {
    loaded([SOLO, STUDIO, STUDIO_PLUS]);
    renderPage();
    expect(planNames()).toEqual(["Solo", "Studio", "Studio Plus"]);
    expect(gridOf("Solo").children).toHaveLength(3);
    expect(gridOf("Solo")).toHaveClass("lg:grid-cols-3");
    expect(gridOf("Solo")).not.toHaveClass("xl:grid-cols-4");
  });

  it("with an older response (no maxSmsPerMonth), its line falls back to the reminders allowance", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(within(card("Free")).getByText("40 reminders a month")).toBeInTheDocument();
    expect(within(card("Free")).queryByText("Email reminders only")).not.toBeInTheDocument();
  });

  it("'Email reminders only' is Free's alone: a paid plan with no SMS still states its number", () => {
    loaded([FREE_LIVE, { ...SOLO, maxSmsPerMonth: 0 }]);
    renderPage();
    expect(within(card("Solo")).getByText("0 SMS reminders a month")).toBeInTheDocument();
  });
});

describe("PricingPage: trial card and pop-ups (LP2 phase 2)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  it("lists the feature chips on the trial card", () => {
    loaded(ALL_PLANS);
    renderPage();
    const chips = screen.getByRole("list", { name: "Included in the trial" });
    expect(within(chips).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Online booking", "Deposits", "Consent forms", "Design approvals", "Reminders", "Client profiles",
    ]);
  });

  it("opens 'What's in the trial' from its trigger, moves focus in, closes on Escape and returns focus", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    const trigger = screen.getByRole("button", { name: "What's in the trial" });
    await user.click(trigger);
    const dialog = await screen.findByRole("dialog", { name: "What's in the trial" });
    expect(dialog).toContainElement(document.activeElement as HTMLElement);
    expect(within(dialog).getByText(/online booking/i)).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(trigger).toHaveFocus();
  });

  it("traps focus inside the open dialog", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    await user.click(screen.getByRole("button", { name: "What's in the trial" }));
    const dialog = await screen.findByRole("dialog");
    for (let i = 0; i < 4; i += 1) {
      await user.tab();
      expect(dialog).toContainElement(document.activeElement as HTMLElement);
    }
  });

  it.each([
    ["the trial card", 0],
    ["the small print", 1],
  ])("opens 'What happens after the trial' from %s and returns focus there", async (_where, index) => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    const triggers = screen.getAllByRole("button", { name: "What happens after the trial" });
    expect(triggers).toHaveLength(2);
    await user.click(triggers[index]);
    const dialog = await screen.findByRole("dialog", { name: "What happens after the trial" });
    expect(dialog).toContainElement(document.activeElement as HTMLElement);
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(triggers[index]).toHaveFocus();
  });

  it("the after-trial dialog states the trial length, the move to Free (POK mode), that data stays, and never says card or charge", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    await user.click(screen.getAllByRole("button", { name: "What happens after the trial" })[0]);
    const dialog = await screen.findByRole("dialog", { name: "What happens after the trial" });
    const text = dialog.textContent ?? "";
    expect(text).toMatch(/14 days/);
    expect(text).toMatch(/move to the Free plan\. Nothing is billed\./);
    expect(text).toMatch(/clients, bookings and files stay/);
    expect(text).toMatch(/from Billing/);
    expect(text).not.toMatch(/card|charg/i);
  });
});

describe("PricingPage: dormant launch offer (LP2 phase 3)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  const FUTURE = "2099-01-31T22:30:00Z";
  const PAST = "2000-01-31T22:30:00Z";
  // percentOff says 80, but the offer prices are NOT 20% of the standard ones: the page must show these exact
  // amounts, proving it never computes a price from the percent.
  const offerFor = (endsAtUtc: string, prices: { interval: string; price: number }[]) => ({ percentOff: 80, endsAtUtc, prices });

  it("strikes nothing when the API sends no offer (today)", () => {
    loaded(ALL_PLANS);
    const { container } = renderPage();
    expect(container.querySelector("s")).toBeNull();
    expect(screen.queryByText(/launch offer/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/-80%/)).not.toBeInTheDocument();
  });

  it("strikes nothing when the offer has already ended", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(PAST, [{ interval: "Monthly", price: 333 }]) }]);
    const { container } = renderPage();
    expect(container.querySelector("s")).toBeNull();
    expect(screen.queryByText(/launch offer/i)).not.toBeInTheDocument();
  });

  it("with a live offer: the struck amount is the standard price, the shown amount comes from offer.prices, the badge reads -80%", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(FUTURE, [{ interval: "Monthly", price: 333 }, { interval: "Yearly", price: 3333 }]) }, STUDIO]);
    renderPage();
    const solo = card("Solo");
    const struck = solo.querySelector("s");
    expect(struck).not.toBeNull();
    // RUN8 Phase 10: read out as the standard price (never charged), not as a former "was" price.
    expect(struck!.textContent?.replace(/\u00a0/g, " ")).toBe("Standard price ALL 2,000");
    expect(within(solo).getByText(/ALL\s333/)).toBeInTheDocument();
    expect(within(solo).queryByText(/ALL\s400\b/)).not.toBeInTheDocument(); // 20% of 2,000: never computed
    expect(within(solo).getByRole("link", { name: /choose solo.*-80%/i })).toHaveAttribute("href", "/register");
    expect(card("Studio").querySelector("s")).toBeNull();
  });

  it("shows the launch strip with the offer's last day (a plain Europe/Tirane date), and the small print's after-the-offer sentence", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(FUTURE, [{ interval: "Monthly", price: 333 }]) }]);
    renderPage();
    expect(screen.getByText("Launch offer: 80% off, last day 31 January 2099")).toBeInTheDocument();
    expect(screen.getByText(/after 31 January 2099/i)).toBeInTheDocument();
  });

  it("RUN8 Phase 10: under the offer price, until when it runs and the plan's own standard price after that", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(FUTURE, [{ interval: "Monthly", price: 333 }, { interval: "Yearly", price: 3333 }]) }, STUDIO]);
    renderPage();
    expect(within(card("Solo")).getByTestId("offer-standard-price").textContent?.replace(/\u00a0/g, " "))
      .toBe("Launch offer until 31 January 2099. Standard price after that: ALL 2,000 a month");
    expect(within(card("Studio")).queryByTestId("offer-standard-price")).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    expect(within(card("Solo")).getByTestId("offer-standard-price").textContent?.replace(/\u00a0/g, " "))
      .toBe("Launch offer until 31 January 2099. Standard price after that: ALL 20,000 a year");
  });

  it("RUN8 Phase 10: once the offer has ended, only the standard price: no struck amount and no offer line", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(PAST, [{ interval: "Monthly", price: 333 }]) }]);
    renderPage();
    expect(within(card("Solo")).queryByTestId("offer-standard-price")).not.toBeInTheDocument();
    expect(card("Solo").querySelector("s")).toBeNull();
    expect(within(card("Solo")).getByText(/ALL\s2,000/)).toBeInTheDocument();
  });

  it("on Annual, an offer with no yearly price leaves the plain yearly price", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(FUTURE, [{ interval: "Monthly", price: 333 }]) }]);
    renderPage();
    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    const solo = card("Solo");
    expect(solo.querySelector("s")).toBeNull();
    expect(within(solo).getByText(/ALL\s20,000 a year/)).toBeInTheDocument();
    expect(within(solo).queryByText(/-80%/)).not.toBeInTheDocument();
  });

  it("on Annual with a yearly offer: the struck yearly total and the offer's yearly total, per month from the offer", () => {
    loaded([FREE, { ...SOLO, offer: offerFor(FUTURE, [{ interval: "Monthly", price: 333 }, { interval: "Yearly", price: 3333 }]) }]);
    renderPage();
    fireEvent.click(screen.getByRole("radio", { name: /annual/i }));
    const solo = card("Solo");
    expect(within(solo).getByText(/ALL\s277/)).toBeInTheDocument(); // floor(3,333 / 12)
    const struck = Array.from(solo.querySelectorAll("s")).map((s) => s.textContent);
    expect(struck.some((t) => /ALL\s20,000/.test(t ?? ""))).toBe(true);
    expect(within(solo).getByText(/ALL\s3,333 a year/)).toBeInTheDocument();
  });
});

describe("PricingPage: launch-offer countdown (LP2 phase 5)", () => {
  // Fake clock: 13 Jan 2027 22:00 UTC. The offer ends 16 Jan 00:00 Europe/Tirane = 15 Jan 23:00 UTC: 2 days 1 h away.
  const START = new Date("2027-01-13T22:00:00Z");
  const ENDS = "2027-01-15T23:00:00Z";
  const liveSolo = { ...SOLO, offer: { percentOff: 80, endsAtUtc: ENDS, prices: [{ interval: "Monthly", price: 400 }] } };

  beforeEach(() => {
    mockUseGetPublicPlansQuery.mockReset();
    vi.useFakeTimers({ now: START });
  });
  afterEach(() => {
    cleanup();
    vi.useRealTimers();
    vi.restoreAllMocks();
  });

  it("shows the time left in the launch strip, after the end date, with no aria-live", () => {
    loaded([FREE, liveSolo]);
    renderPage();
    const countdown = screen.getByText("Ends in 2 days 1 h", { exact: false });
    expect(countdown.closest("p")).toHaveTextContent("Launch offer: 80% off, last day 15 January 2027. Ends in 2 days 1 h");
    expect(countdown.closest("[aria-live]")).toBeNull();
  });

  it("ticks each minute, and at the end drops the countdown, the struck prices and the badge together, without a remount", () => {
    loaded([FREE, liveSolo]);
    const { container } = renderPage();
    const heading = screen.getByRole("heading", { level: 1 });
    expect(container.querySelector("s")).not.toBeNull();
    expect(within(card("Solo")).getByText("-80%")).toBeInTheDocument();

    act(() => { vi.advanceTimersByTime(2 * 86_400_000 + 30 * 60_000); }); // 30 min before the end
    expect(screen.getByText(/Ends in 31 min/)).toBeInTheDocument();

    act(() => { vi.advanceTimersByTime(31 * 60_000); }); // past the end, at the next minute tick
    expect(screen.queryByText(/Ends in/)).not.toBeInTheDocument();
    expect(screen.queryByText(/launch offer/i)).not.toBeInTheDocument();
    expect(container.querySelector("s")).toBeNull();
    expect(within(card("Solo")).queryByText("-80%")).not.toBeInTheDocument();
    expect(within(card("Solo")).getByText(/ALL\s2,000/)).toBeInTheDocument();
    expect(screen.queryByText(/standard price applies/)).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 1 })).toBe(heading);
  });

  it("with no offer there is no countdown and no clock running", () => {
    const setIntervalSpy = vi.spyOn(globalThis, "setInterval");
    loaded(ALL_PLANS);
    renderPage();
    act(() => { vi.advanceTimersByTime(5 * 60_000); });
    expect(screen.queryByText(/Ends in/)).not.toBeInTheDocument();
    expect(setIntervalSpy).not.toHaveBeenCalledWith(expect.any(Function), 60_000);
  });

  it("clears its minute interval on unmount", () => {
    const clearIntervalSpy = vi.spyOn(globalThis, "clearInterval");
    loaded([FREE, liveSolo]);
    const { unmount } = renderPage();
    act(() => { vi.advanceTimersByTime(61_000); }); // past the minute alignment: the interval is running
    clearIntervalSpy.mockClear();
    unmount();
    expect(clearIntervalSpy).toHaveBeenCalled();
  });

  it("states the after-offer rule in the small print, only while the offer shows", () => {
    loaded([FREE, liveSolo]);
    renderPage();
    expect(
      screen.getByText(
        "After 15 January 2027, the standard price applies. If you subscribed during the offer, you'll hear from us at least 30 days before your price changes.",
      ),
    ).toBeInTheDocument();
  });
});

describe("PricingPage: trial length from the catalogue (W2 trialDays)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  const withTrial = (days: number | null | undefined): PublicPlanResponse[] =>
    [{ ...FREE, trialDays: null }, ...[SOLO, STUDIO, STUDIO_PLUS].map((p) => ({ ...p, trialDays: days }))];

  async function trialTexts(): Promise<string[]> {
    const user = userEvent.setup();
    const texts: string[] = [
      screen.getByRole("heading", { level: 2, name: /^\d+ days free\./ }).textContent ?? "",
      screen.getByText(/-day trial needs no card/).textContent ?? "",
    ];
    for (const name of ["What's in the trial", "What happens after the trial"]) {
      await user.click(screen.getAllByRole("button", { name })[0]);
      texts.push((await screen.findByRole("dialog", { name })).textContent ?? "");
      await user.keyboard("{Escape}");
    }
    return texts;
  }

  it("says the API's trialDays everywhere: title, small print and both pop-ups (21)", async () => {
    loaded(withTrial(21));
    renderPage();
    const [title, smallPrint, includes, ends] = await trialTexts();
    expect(title).toBe("21 days free. No card needed.");
    expect(smallPrint).toBe("The 21-day trial needs no card and charges nothing.");
    expect(includes).toMatch(/For 21 days, your studio gets all of it:/);
    expect(ends).toMatch(/The trial lasts 21 days\./);
    expect([title, smallPrint, includes, ends].join(" ")).not.toMatch(/\b14\b/);
  });

  it.each([
    ["the field is absent (an older API)", undefined],
    ["trialDays is on Free only (null on the paid plans)", null],
    ["trialDays is not a whole number", 10.5],
    ["trialDays is zero", 0],
    ["trialDays is negative", -3],
  ])("falls back to 14 when %s", async (_label, days) => {
    loaded(withTrial(days));
    renderPage();
    const [title, smallPrint, includes, ends] = await trialTexts();
    expect(title).toBe("14 days free. No card needed.");
    expect(smallPrint).toBe("The 14-day trial needs no card and charges nothing.");
    expect(includes).toMatch(/For 14 days/);
    expect(ends).toMatch(/The trial lasts 14 days\./);
  });

  it("with W2's exact live names (Free / Solo / Studio / Studio Plus), the 'Best for most studios' chip is on Studio only", () => {
    loaded(withTrial(14));
    renderPage();
    expect(screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent)).toEqual(
      expect.arrayContaining(["Solo", "Studio", "Studio Plus"]),
    );
    expect(screen.getAllByText("Best for most studios")).toHaveLength(1);
    expect(within(card("Studio")).getByText("Best for most studios")).toBeInTheDocument();
    for (const other of ["Solo", "Studio Plus"]) {
      expect(within(card(other)).queryByText("Best for most studios")).not.toBeInTheDocument();
    }
  });
});

describe("PricingPage: marketing's copy and the three new slots (5 Dec)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  const LIVE_OFFER = { percentOff: 80, endsAtUtc: "2099-01-31T22:30:00Z", prices: [{ interval: "Monthly", price: 333 }] };
  const TRIAL_TITLE = "14 days free. No card needed.";
  const HIGHLIGHT = "Get your bookings out of the DMs";
  // P16: the one price line (W9: its Stripe-mode variant is gone).
  const PRICE_LINE = "Nothing to pay today. When the trial ends, you move to the Free plan until you choose a paid one.";

  async function showPeriod(period: "Monthly" | "Annual") {
    if (period === "Annual") await userEvent.setup().click(screen.getByRole("radio", { name: /annual/i }));
  }

  // RUN16: counsel's signed 3.4, verbatim, in the small print.
  it("states counsel's VAT sentence in the small print", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(screen.getByText("Prices in lek. Final prices: nothing is added at checkout.")).toBeInTheDocument();
  });

  it("renders marketing's headline, sub-line, trial text and button", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Start free. Pay when your studio grows.");
    expect(
      screen.getByText("Try every feature free, then choose what fits. We take no cut of your bookings: clients pay your studio directly."),
    ).toBeInTheDocument();
    const trial = card(TRIAL_TITLE);
    expect(
      within(trial).getByText("Set up your studio and use every feature for the whole trial. We don't ask for a card, and we don't charge you."),
    ).toBeInTheDocument();
    expect(within(trial).getByRole("link", { name: "Start your free trial" })).toHaveAttribute("href", "/register");
  });

  it("'What's in the trial' has marketing's intro and six points", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    await user.click(screen.getByRole("button", { name: "What's in the trial" }));
    const dialog = await screen.findByRole("dialog", { name: "What's in the trial" });
    expect(within(dialog).getByText("For 14 days, your studio gets all of it:")).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "Online booking, with deposits you set",
      "Digital consent and intake forms",
      "Design approvals with your clients",
      "Client profiles and tattoo history",
      "Automatic email and SMS reminders",
      "Studio and artist pages, plus a booking widget for your own site",
    ]);
  });

  it("'What happens after the trial' has marketing's four points (POK mode)", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    await user.click(screen.getAllByRole("button", { name: "What happens after the trial" })[0]);
    const dialog = await screen.findByRole("dialog", { name: "What happens after the trial" });
    expect(within(dialog).getAllByRole("listitem").map((li) => li.textContent)).toEqual([
      "You start without giving any payment details.",
      "When it ends, you move to the Free plan. Nothing is billed.",
      "Your clients, bookings and files stay put.",
      "Pick a paid plan any time from Billing in the app.",
    ]);
  });

  it.each(["Monthly", "Annual"] as const)("P8 sits directly under the trial title on %s", async (period) => {
    loaded(ALL_PLANS);
    renderPage();
    await showPeriod(period);
    const title = screen.getByRole("heading", { level: 2, name: TRIAL_TITLE });
    expect(title.nextElementSibling).toHaveTextContent(HIGHLIGHT);
    // The card's highlight colour is the link token (no new colour, no raw palette class).
    expect(title.nextElementSibling).toHaveClass("text-link");
  });

  it.each(["Monthly", "Annual"] as const)("P16 sits in the trial card above its button on %s", async (period) => {
    loaded(ALL_PLANS);
    renderPage();
    await showPeriod(period);
    const trial = card(TRIAL_TITLE);
    const line = within(trial).getByText(PRICE_LINE);
    const button = within(trial).getByRole("link", { name: "Start your free trial" });
    expect(line.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("with a live offer, P16 sits below the offer strip and its countdown, still above the button", () => {
    loaded([FREE, { ...SOLO, offer: LIVE_OFFER }, STUDIO]);
    renderPage();
    const trial = card(TRIAL_TITLE);
    const strip = within(trial).getByText(/Launch offer: 80% off/);
    expect(strip).toHaveTextContent(/Ends in/);
    const line = within(trial).getByText(PRICE_LINE);
    const button = within(trial).getByRole("link", { name: "Start your free trial" });
    expect(strip.compareDocumentPosition(line) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(line.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("without an offer, P16 is still there", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(screen.queryByText(/launch offer/i)).not.toBeInTheDocument();
    expect(within(card(TRIAL_TITLE)).getByText(PRICE_LINE)).toBeInTheDocument();
  });

  it("P16 and P23 never say card or charge", async () => {
    const user = userEvent.setup();
    loaded(ALL_PLANS);
    renderPage();
    expect(within(card(TRIAL_TITLE)).getByText(PRICE_LINE).textContent).not.toMatch(/card|charg/i);
    await user.click(screen.getAllByRole("button", { name: "What happens after the trial" })[0]);
    const dialog = await screen.findByRole("dialog", { name: "What happens after the trial" });
    expect(dialog.textContent).not.toMatch(/card|charg/i);
  });

  it("shows a tagline under each plan's name, matched by the live name", () => {
    loaded(ALL_PLANS);
    renderPage();
    for (const [name, tagline] of [
      ["Free", "For getting started, or working alone"],
      ["Solo", "For artists working on their own"],
      ["Studio", "For a small team of artists"],
      ["Studio Plus", "For larger, busier studios"],
    ]) {
      expect(within(card(name)).getByText(tagline)).toBeInTheDocument();
    }
  });

  it("shows no tagline on a plan name it doesn't know (nor on a name that is an Object property)", () => {
    loaded([FREE, { ...SOLO, name: "Pro" }, { ...STUDIO, name: "constructor" }]);
    renderPage();
    for (const name of ["Pro", "constructor"]) {
      const c = card(name);
      expect(within(c).queryByText(/^For /)).not.toBeInTheDocument();
      expect(c.querySelector("h2 + p, div + p.text-muted-foreground")).toBeNull();
    }
  });
});

// W9 / MK1 (9 Dec 2026): Stripe billing is gone, so there is one outcome. Before, the page showed a Stripe-mode line
// ("choose a plan to keep using everything", read-only for 7 days) whenever the API sent `trialEndsOnFree: false`, sent
// no such field.
describe("PricingPage: a trial that ends moves the studio to the Free plan (W9 / MK1)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  const TRIAL_TITLE = "14 days free. No card needed.";
  const FREE_LINE = "Nothing to pay today. When the trial ends, you move to the Free plan until you choose a paid one.";
  const FREE_POINT = "When it ends, you move to the Free plan. Nothing is billed.";
  const OLD_STRIPE_LINE = "Nothing to pay today. When the trial ends, choose a plan to keep using everything.";

  async function afterTrialPoints(trigger: number): Promise<string[]> {
    const user = userEvent.setup();
    await user.click(screen.getAllByRole("button", { name: "What happens after the trial" })[trigger]);
    const dialog = await screen.findByRole("dialog", { name: "What happens after the trial" });
    const points = within(dialog).getAllByRole("listitem").map((li) => li.textContent ?? "");
    await user.keyboard("{Escape}");
    return points;
  }

  it("the price line and both after-trial pop-ups say Free, never read-only", async () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(within(card("Solo")).getByText(/ALL\s2,000/)).toBeInTheDocument();
    expect(within(card(TRIAL_TITLE)).getByText(FREE_LINE)).toBeInTheDocument();
    expect(screen.queryByText(OLD_STRIPE_LINE)).not.toBeInTheDocument();
    for (const trigger of [0, 1]) {
      const points = await afterTrialPoints(trigger);
      expect(points).toEqual([
        "You start without giving any payment details.",
        FREE_POINT,
        "Your clients, bookings and files stay put.",
        "Pick a paid plan any time from Billing in the app.",
      ]);
      expect(points.join(" ")).not.toMatch(/read-only|7 days/);
    }
  });

  it.each([
    ["true", true],
    ["false", false],
  ])("a `trialEndsOnFree: %s` the API still sends for older bundles changes nothing", async (_label, flag) => {
    loaded(ALL_PLANS.map((p) => ({ ...p, trialEndsOnFree: flag } as PublicPlanResponse)));
    renderPage();
    expect(within(card(TRIAL_TITLE)).getByText(FREE_LINE)).toBeInTheDocument();
    expect((await afterTrialPoints(0))[1]).toBe(FREE_POINT);
  });

  it("the copy exports no Stripe-mode variant any more, and neither outcome string says card or charge", async () => {
    const copy: Record<string, unknown> = await import("@/features/public/pricingCopy");
    expect(Object.keys(copy).filter((name) => /stripe/i.test(name))).toEqual([]);
    expect(copy.TRIAL_PRICE_LINE).toBe(FREE_LINE);
    expect((copy.TRIAL_ENDS_POINTS as ReadonlyArray<string>)[1]).toBe(FREE_POINT);
    for (const text of [FREE_LINE, FREE_POINT]) expect(text).not.toMatch(/card|charg/i);
  });
});

// D29 step 1 (8 Dec), RUN8 option A (10 Dec): "Cancel in the app any time. Export your clients, appointments and
// payments." under the plans, only while the API says so (showCancelExportLine, server setting Pricing:ShowCancelExportLine).
describe("PricingPage: the cancel-and-export line follows the server setting (D29 step 1)", () => {
  beforeEach(() => mockUseGetPublicPlansQuery.mockReset());
  afterEach(cleanup);

  const LINE = "Cancel in the app any time. Export your clients, appointments and payments.";
  const LINK = /Export your clients, appointments and payments/;
  const ON_PLANS: PublicPlanResponse[] = ALL_PLANS.map((p) => ({ ...p, showCancelExportLine: true }));
  const OFF_PLANS: PublicPlanResponse[] = ALL_PLANS.map((p) => ({ ...p, showCancelExportLine: false }));
  const line = () => screen.queryByTestId("pricing-cancel-export-line");

  it("setting off (false on every plan): the line is absent", () => {
    loaded(OFF_PLANS);
    renderPage();
    expect(line()).not.toBeInTheDocument();
    expect(screen.queryByText(/No contract/)).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: LINK })).not.toBeInTheDocument();
  });

  it("field absent (an API from before this change): the line is absent, the safe default", () => {
    loaded(ALL_PLANS);
    renderPage();
    expect(line()).not.toBeInTheDocument();
  });

  it("setting on: the line reads as one sentence run, naming the three exports and never 'your data'", () => {
    loaded(ON_PLANS);
    renderPage();
    const shown = line();
    expect(shown).toBeInTheDocument();
    // The visible text, without the screen-reader-only "(opens in a new tab)".
    const visible = shown!.cloneNode(true) as HTMLElement;
    visible.querySelectorAll(".sr-only").forEach((n) => n.remove());
    expect(visible.textContent).toBe(LINE);
    expect(shown!.textContent).not.toMatch(/your data/i);
    // RUN8 D29: "No contract" is gone from the page entirely.
    expect(screen.queryByText(/No contract/i)).not.toBeInTheDocument();
  });

  it("setting on: the export sentence links to the manual's section, in a new tab, and says so to screen readers", () => {
    loaded(ON_PLANS);
    renderPage();
    const link = within(line()!).getByRole("link");
    // jsdom's name computation drops the space that starts the screen-reader-only part; a browser keeps it
    // (e2e/accessibility.spec.ts checks the name there), so the text is asserted and the name is matched loosely.
    expect(link.textContent).toBe("Export your clients, appointments and payments (opens in a new tab)");
    expect(link).toHaveAccessibleName(/^Export your clients, appointments and payments\s*\(opens in a new tab\)$/);
    expect(link).toHaveAttribute("href", "/user-manual/index.html#owner-data-export");
    expect(link).toHaveAttribute("target", "_blank");
    expect(link.getAttribute("rel")).toContain("noopener");
  });

  it("setting on: the line sits under the plan cards and above the small print", () => {
    loaded(ON_PLANS);
    renderPage();
    const lastCard = card("Studio Plus");
    const smallPrint = within(screen.getByRole("main")).getByRole("link", { name: "Studio Terms" });
    expect(lastCard.compareDocumentPosition(line()!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(line()!.compareDocumentPosition(smallPrint) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("is not shown while plans load, when the request fails, or with no plans", () => {
    for (const state of [
      { data: undefined, isLoading: true, isError: false },
      { data: undefined, isLoading: false, isError: true },
      { data: [] as PublicPlanResponse[], isLoading: false, isError: false },
    ]) {
      mockUseGetPublicPlansQuery.mockReturnValue(state);
      renderPage();
      expect(line()).not.toBeInTheDocument();
      cleanup();
    }
  });

  it("the link's target exists: the manual has the section, and in-app Help has the same article", () => {
    const [path, hash] = CANCEL_EXPORT_HELP_HREF.split("#");
    expect(path).toBe("/user-manual/index.html");
    expect(userManualHtml).toContain(`<section id="${hash}" data-role="owner">`);
    expect(userManualHtml).toContain(`<a href="#${hash}" data-nav-link>Take your data with you</a>`);
    const article = HELP_ARTICLES.find((a) => a.id === hash);
    expect(article?.title).toBe("Take your data with you");
    expect(article?.roles).toEqual(["owner"]);
  });
});
