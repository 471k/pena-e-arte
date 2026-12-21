import { describe, it, expect, vi, afterEach, beforeAll, afterAll } from "vitest";
import { render, screen, cleanup, within, act } from "@testing-library/react";
import { COLOR_SCHEME_KEY, setColorScheme, resetColorSchemeForTests } from "@/shared/theme/colorScheme";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { billingApi } from "@/features/billing/billingApi";
import { artistsApi } from "@/features/artists/artistsApi";
import type { SubscriptionResponse } from "@/features/billing/billing.types";
import { UserMenu } from "../UserMenu";
import { AccountMenuActionsContext, type AccountMenuActions } from "../accountMenuActions";

type Role = "admin" | "owner" | "artist" | "client";

const SUB: SubscriptionResponse = {
  id: "sub-1", studioId: "stud-1", planId: "plan-free", billingInterval: "Monthly", pendingPlanId: null,
  pendingBillingInterval: null, status: "Active", trialExpiresAt: null, currentPeriodEnd: "2027-01-21T00:00:00Z",
  gracePeriodEnd: "2027-01-28T00:00:00Z", cancelAtPeriodEnd: false, billingProvider: "Pok", pokCurrency: null,
  pokSubscriptionState: null, pastDueSince: null, pokBilled: false,
};
let subscription: SubscriptionResponse = SUB;

const server = setupServer(
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(subscription)),
  http.get("http://localhost/api/v1/billing/plans", () => HttpResponse.json([
    { id: "plan-free", name: "Free", prices: [] }, { id: "plan-pro", name: "Pro", prices: [] },
  ])),
  http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json({ id: "artist-7" })),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); subscription = SUB; });
afterAll(() => server.close());

function makeStore(role: Role = "admin") {
  return configureStore({
    reducer: { auth: authReducer, [billingApi.reducerPath]: billingApi.reducer, [artistsApi.reducerPath]: artistsApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware, artistsApi.middleware),
    preloadedState: {
      auth: {
        user: { id: "u1", email: "test@test.com", name: "Gabriel" },
        token: "tok",
        tenantId: role === "admin" ? null : "stud-1",
        role,
        pendingReferralCode: null, impersonation: null,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

function renderMenu(
  { onLogout = vi.fn(), role = "admin", actions = {}, context }:
  { onLogout?: () => void; role?: Role; actions?: AccountMenuActions; context?: React.ReactNode } = {},
) {
  return render(
    <Provider store={makeStore(role)}>
      <MemoryRouter>
        <AccountMenuActionsContext.Provider value={actions}>
          <UserMenu onLogout={onLogout} context={context} />
        </AccountMenuActionsContext.Provider>
      </MemoryRouter>
    </Provider>,
  );
}

async function open(user: ReturnType<typeof userEvent.setup>) {
  await user.click(screen.getByRole("button", { name: /user menu$/i }));
  return screen.findByRole("menu");
}

function itemNames(menu: HTMLElement): string[] {
  return within(menu).getAllByRole("menuitem").map((i) => (i.textContent ?? "").trim());
}

afterEach(cleanup);

describe("UserMenu", () => {
  it("keeps its padding, gap and chevron in px, so 200% text does not push it off a 320px header", () => {
    renderMenu();
    const button = screen.getByRole("button", { name: /user menu$/i });
    expect(button.className).toContain("px-[8px]");
    expect(button.className).toContain("gap-[4px]");
    expect(button.className).not.toMatch(/(^| )(px-2|gap-1)( |$)/);
    expect(button.querySelector("svg.lucide-chevron-down")!.getAttribute("class")).toContain("size-[12px]");
  });

  it("caps the open menu at the screen width, so 200% text can't push its labels off the left edge", async () => {
    const user = userEvent.setup();
    renderMenu();
    const menu = await open(user);
    expect(menu.className).toContain("max-w-[calc(100vw-32px)]");
  });

  it("looks like the app's popovers: bg-popover, shadow-xl, w-72, 40px items in the foreground colour (2.8)", async () => {
    const user = userEvent.setup();
    renderMenu();
    const menu = await open(user);
    expect(menu.className).toMatch(/\bbg-popover\b/);
    expect(menu.className).toMatch(/\bshadow-xl\b/);
    expect(menu.className).toMatch(/\bw-72\b/);
    for (const item of within(menu).getAllByRole("menuitem")) {
      expect(item.className).toMatch(/\bmin-h-10\b/);
      expect(item.className).toMatch(/\btext-foreground\b/);
    }
  });

  it("starts with the name and email", async () => {
    const user = userEvent.setup();
    renderMenu();
    const identity = within(await open(user)).getByTestId("account-menu-identity");
    expect(identity).toHaveTextContent("Gabriel");
    expect(identity).toHaveTextContent("test@test.com");
  });

  it("shows the studio-and-role line it is given, and nothing extra without it (S08)", async () => {
    const user = userEvent.setup();
    const { unmount } = renderMenu({ role: "client", context: <span>Tinta &amp; Alma · Client</span> });
    await open(user);
    expect(screen.getByText("Tinta & Alma · Client")).toBeInTheDocument();
    unmount();
    renderMenu();
    await open(user);
    expect(screen.queryByText(/·/)).toBeNull();
  });

  it("WCAG 2.5.3: the button's name carries the name and role it shows, in order, then says it is the user menu", () => {
    renderMenu();
    const button = screen.getByRole("button", { name: /user menu$/i });
    expect(button).toHaveAccessibleName("Gabriel, Admin, user menu");
    expect((button.textContent ?? "").trim()).toBe("Gabriel Admin");
  });

  it("chevron has text-muted-foreground/70 and no opacity-50 (contrast fix)", () => {
    renderMenu();
    const svg = screen.getByRole("button", { name: /user menu/i }).querySelector("svg");
    expect(svg?.getAttribute("class")).toMatch(/muted-foreground/);
    expect(svg?.getAttribute("class")).not.toMatch(/opacity-50/);
  });

  // ── Items per role (2.8) ──────────────────────────────────────────────────────

  it("admin: the account's own pages and Log out, nothing that has no page for them", async () => {
    const user = userEvent.setup();
    renderMenu({ role: "admin" });
    expect(itemNames(await open(user))).toEqual(["Change password", "Change email", "Signed-in devices", "Log out"]);
  });

  it("owner: the studio box with the plan, Studio settings, Billing and plan, help, feedback, account, Log out", async () => {
    const user = userEvent.setup();
    renderMenu({ role: "owner", context: <span>Ink House · Owner</span>, actions: { openHelp: vi.fn(), onFeedback: vi.fn() } });
    const menu = await open(user);
    const box = within(menu).getByTestId("account-menu-studio");
    expect(box).toHaveTextContent("Ink House · Owner");
    expect(await within(box).findByText("Free · Active")).toBeInTheDocument();
    expect(itemNames(menu)).toEqual([
      "Upgrade", "Studio settings", "Billing and plan", "Help and guides", "Send feedback",
      "Change password", "Change email", "Signed-in devices", "Log out",
    ]);
    expect(within(menu).getByRole("menuitem", { name: "Upgrade" })).toHaveAttribute("href", "/billing/subscribe");
    expect(within(menu).getByRole("menuitem", { name: "Studio settings" })).toHaveAttribute("href", "/studios/me");
    expect(within(menu).getByRole("menuitem", { name: "Billing and plan" })).toHaveAttribute("href", "/billing");
  });

  it("owner on a paid plan: no Upgrade", async () => {
    subscription = { ...SUB, planId: "plan-pro" };
    const user = userEvent.setup();
    renderMenu({ role: "owner" });
    const menu = await open(user);
    expect(await within(menu).findByText("Pro · Active")).toBeInTheDocument();
    expect(within(menu).queryByRole("menuitem", { name: "Upgrade" })).not.toBeInTheDocument();
  });

  it("owner on a trial: the days left, and Upgrade", async () => {
    subscription = { ...SUB, planId: "plan-pro", status: "Trialing", trialExpiresAt: new Date(Date.now() + 5 * 86_400_000).toISOString() };
    const user = userEvent.setup();
    renderMenu({ role: "owner" });
    const menu = await open(user);
    expect(await within(menu).findByText("Pro · Trial: 5 days left")).toBeInTheDocument();
    expect(within(menu).getByRole("menuitem", { name: "Upgrade" })).toBeInTheDocument();
  });

  it("artist: Your profile is their own artist page", async () => {
    const user = userEvent.setup();
    renderMenu({ role: "artist", actions: { openHelp: vi.fn(), onFeedback: vi.fn() } });
    const menu = await open(user);
    const profile = await within(menu).findByRole("menuitem", { name: "Your profile" });
    expect(profile).toHaveAttribute("href", "/artists/artist-7");
    expect(itemNames(menu)).toEqual([
      "Your profile", "Help and guides", "Send feedback", "Change password", "Change email", "Signed-in devices", "Log out",
    ]);
  });

  it("client: Your profile is /clients/me, and Help, with no feedback (clients have none)", async () => {
    const user = userEvent.setup();
    renderMenu({ role: "client", actions: { openHelp: vi.fn() } });
    const menu = await open(user);
    expect(within(menu).getByRole("menuitem", { name: "Your profile" })).toHaveAttribute("href", "/clients/me");
    expect(itemNames(menu)).toEqual([
      "Your profile", "Help and guides", "Change password", "Change email", "Signed-in devices", "Log out",
    ]);
  });

  it("Help and guides opens the Help panel; Send feedback opens the layout's dialog", async () => {
    const openHelp = vi.fn();
    const onFeedback = vi.fn();
    const user = userEvent.setup();
    renderMenu({ role: "owner", actions: { openHelp, onFeedback } });
    await user.click(within(await open(user)).getByRole("menuitem", { name: "Help and guides" }));
    expect(openHelp).toHaveBeenCalledOnce();
    await user.click(within(await open(user)).getByRole("menuitem", { name: "Send feedback" }));
    expect(onFeedback).toHaveBeenCalledOnce();
  });

  it("links to the account pages", async () => {
    const user = userEvent.setup();
    renderMenu();
    const menu = await open(user);
    expect(within(menu).getByRole("menuitem", { name: "Change password" })).toHaveAttribute("href", "/account/change-password");
    expect(within(menu).getByRole("menuitem", { name: "Change email" })).toHaveAttribute("href", "/account/change-email");
    expect(within(menu).getByRole("menuitem", { name: "Signed-in devices" })).toHaveAttribute("href", "/account/devices");
  });

  it("calls onLogout when Log out is chosen", async () => {
    const onLogout = vi.fn();
    const user = userEvent.setup();
    renderMenu({ onLogout });
    await user.click(within(await open(user)).getByRole("menuitem", { name: "Log out" }));
    expect(onLogout).toHaveBeenCalledOnce();
  });

  it("closes when an item is chosen", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(within(await open(user)).getByRole("menuitem", { name: "Change email" }));
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
  });

  // ── Keyboard ──────────────────────────────────────────────────────────────────

  it("opens from the keyboard, moves with the arrows, and Escape closes it and returns focus to the button", async () => {
    const user = userEvent.setup();
    renderMenu();
    const trigger = screen.getByRole("button", { name: /user menu$/i });
    trigger.focus();
    await user.keyboard("{Enter}");
    const menu = await screen.findByRole("menu");
    const items = [...within(menu).getAllByRole("menuitem"), ...within(menu).getAllByRole("menuitemradio")];
    await user.keyboard("{ArrowDown}");
    expect(items).toContain(document.activeElement);
    const first = document.activeElement;
    await user.keyboard("{ArrowDown}");
    expect(document.activeElement).not.toBe(first);
    expect(items).toContain(document.activeElement);
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
    expect(document.activeElement).toBe(trigger);
  });

  it("closes on an outside click", async () => {
    const user = userEvent.setup();
    renderMenu();
    await open(user);
    await user.click(document.body);
    expect(screen.queryByRole("menu")).not.toBeInTheDocument();
  });

  // ── Theme (OWNER-DASHBOARD 3.4) ───────────────────────────────────────────────

  describe("Theme", () => {
    afterEach(() => {
      act(() => setColorScheme("device"));
      localStorage.clear();
      resetColorSchemeForTests();
    });

    const radios = (menu: HTMLElement) => within(menu).getAllByRole("menuitemradio");
    const checked = (menu: HTMLElement) =>
      radios(menu).filter((r) => r.getAttribute("aria-checked") === "true").map((r) => (r.textContent ?? "").trim());

    it.each(["admin", "owner", "artist", "client"] as const)("%s: Device, Light and Dark under Theme, Device checked", async (role) => {
      const user = userEvent.setup();
      renderMenu({ role });
      const menu = await open(user);
      expect(within(menu).getByRole("group", { name: "Theme" })).toBeInTheDocument();
      expect(radios(menu).map((r) => (r.textContent ?? "").trim())).toEqual(["Device", "Light", "Dark"]);
      expect(checked(menu)).toEqual(["Device"]);
    });

    it("picking Dark applies it at once, remembers it, and keeps the menu open with the check moved", async () => {
      const user = userEvent.setup();
      renderMenu();
      const menu = await open(user);
      await user.click(within(menu).getByRole("menuitemradio", { name: "Dark" }));
      expect(document.documentElement.getAttribute("data-color-scheme")).toBe("dark");
      expect(localStorage.getItem(COLOR_SCHEME_KEY)).toBe("dark");
      expect(screen.getByRole("menu")).toBeInTheDocument();
      expect(checked(menu)).toEqual(["Dark"]);
      await user.click(within(menu).getByRole("menuitemradio", { name: "Device" }));
      expect(document.documentElement.hasAttribute("data-color-scheme")).toBe(false);
      expect(localStorage.getItem(COLOR_SCHEME_KEY)).toBeNull();
    });

    it("opens with the stored choice checked", async () => {
      localStorage.setItem(COLOR_SCHEME_KEY, "light");
      resetColorSchemeForTests();
      const user = userEvent.setup();
      renderMenu();
      expect(checked(await open(user))).toEqual(["Light"]);
    });

    it("works from the keyboard: arrow to Light, Enter picks it", async () => {
      const user = userEvent.setup();
      renderMenu();
      const menu = await open(user);
      within(menu).getByRole("menuitemradio", { name: "Device" }).focus();
      await user.keyboard("{ArrowDown}");
      expect(document.activeElement).toBe(within(menu).getByRole("menuitemradio", { name: "Light" }));
      await user.keyboard("{Enter}");
      expect(document.documentElement.getAttribute("data-color-scheme")).toBe("light");
      expect(checked(menu)).toEqual(["Light"]);
    });
  });
});
