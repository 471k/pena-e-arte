import { describe, it, expect } from "vitest";
import { render, screen, fireEvent } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { PublicPageHeader } from "@/features/public/components/PublicPageHeader";
import type { Role } from "@/shared/types/roles";

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(token: string | null, role: Role | null = null) {
  return configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      auth: {
        user: token ? { id: "u-001", email: "test@example.com" } : null,
        token,
        tenantId: null,
        role,
        refreshToken: null,
        pendingReferralCode: null, impersonation: null,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

function renderHeader(token: string | null = null, role: Role | null = null) {
  render(
    <Provider store={makeStore(token, role)}>
      <MemoryRouter>
        <PublicPageHeader />
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("PublicPageHeader", () => {
  describe("logged-out state", () => {
    it("renders the brand mark with link home (REDESIGN-INK-RELAND R7)", () => {
      renderHeader(null);
      const brand = screen.getByRole("link", { name: "TattooOS — Home" });
      expect(brand).toHaveAttribute("href", "/");
    });

    it("renders 'Sign in' link pointing to /login", () => {
      renderHeader(null);
      expect(screen.getByRole("link", { name: /sign in/i })).toHaveAttribute("href", "/login");
    });

    it("renders 'Sign up' link pointing to /client-register", () => {
      renderHeader(null);
      expect(screen.getByRole("link", { name: /sign up/i })).toHaveAttribute(
        "href",
        "/client-register",
      );
    });

    // LP1 (2026-12-04): "For studios" -> /features replaced the header's "Register studio".
    it("renders a 'For studios' link pointing to /features, and no link to /register", () => {
      renderHeader(null);
      expect(screen.getByRole("link", { name: "For studios" })).toHaveAttribute("href", "/features");
      expect(document.querySelectorAll('a[href="/register"]')).toHaveLength(0);
    });

    it.each(["Discover", "Sign in", "Sign up", "For studios"])("gives the %s link a 44px minimum height (FU1)", (name) => {
      renderHeader(null);
      expect(screen.getByRole("link", { name })).toHaveClass("min-h-11", "inline-flex", "items-center");
    });

    // STUDIO-PAGE (22 Dec 2026): a plain outline, as Discover's header has had since DISCOVER-FIXES. The violet on a public
    // page belongs to its own main button.
    it("styles 'For studios' as a plain outline through tokens", () => {
      renderHeader(null);
      const link = screen.getByRole("link", { name: "For studios" });
      expect(link).toHaveClass("border-border", "text-foreground");
      expect(link.className).toMatch(/focus-visible:ring-ring/);
      expect(link.className).not.toMatch(/violet-|primary/);
    });

    it("does not render the initials avatar button", () => {
      renderHeader(null);
      expect(screen.queryByRole("button", { name: /account menu/i })).not.toBeInTheDocument();
    });
  });

  describe("logged-in state", () => {
    it("renders the initials avatar button", () => {
      renderHeader("fake-token");
      expect(screen.getByRole("button", { name: /account menu/i })).toBeInTheDocument();
    });

    it("styles the avatar button through tokens, not raw violets (LP3)", () => {
      renderHeader("fake-token");
      // FU1: the button is the 44px hit area; the 32px circle that carries the colours is the span inside it.
      const button = screen.getByRole("button", { name: /account menu/i });
      const avatar = button.querySelector("span")!;
      expect(avatar.className).toMatch(/bg-primary\/20/);
      expect(avatar.className).toMatch(/border-primary\/40/);
      expect(avatar.className).toMatch(/text-link/);
      expect(`${button.className} ${avatar.className}`).not.toMatch(/violet-/);
    });

    // FU1 (6 Dec 2026): 44px targets (min-h-11, the app's own standard; WCAG 2.5.5 AAA. 2.5.8 AA asks 24px, which
    // the old 32px already met). Real pixel sizes are measured in e2e/public-page-breakpoints.spec.ts.
    it("gives the avatar button a 44px hit area around its 32px circle", () => {
      renderHeader("fake-token");
      const button = screen.getByRole("button", { name: /account menu/i });
      expect(button).toHaveClass("h-11", "w-11");
      expect(button.querySelector("span")).toHaveClass("h-8", "w-8");
      expect(button).toHaveAccessibleName("Account menu");
    });

    it("gives every account menu item a 44px minimum height", async () => {
      renderHeader("fake-token");
      screen.getByRole("button", { name: /account menu/i }).click();
      const items = await screen.findAllByRole("menuitem");
      expect(items.length).toBeGreaterThanOrEqual(4);
      for (const item of items) expect(item).toHaveClass("min-h-11");
    });

    it("does not render 'Sign in', 'Sign up', 'For studios' or /register links", () => {
      renderHeader("fake-token");
      expect(screen.queryByRole("link", { name: /^sign in$/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("link", { name: /^sign up$/i })).not.toBeInTheDocument();
      expect(screen.queryByRole("link", { name: "For studios" })).not.toBeInTheDocument();
      expect(document.querySelectorAll('a[href="/register"]')).toHaveLength(0);
    });

    it("clicking the avatar opens the dropdown menu", () => {
      renderHeader("fake-token");
      const avatarButton = screen.getByRole("button", { name: /account menu/i });
      expect(avatarButton).toHaveAttribute("aria-expanded", "false");
      fireEvent.click(avatarButton);
      expect(avatarButton).toHaveAttribute("aria-expanded", "true");
    });

    it("dropdown contains a 'Dashboard' link", () => {
      renderHeader("fake-token");
      fireEvent.click(screen.getByRole("button", { name: /account menu/i }));
      expect(screen.getByRole("menuitem", { name: /dashboard/i })).toBeInTheDocument();
    });

    it("dropdown contains a 'Book appointment' link", () => {
      renderHeader("fake-token");
      fireEvent.click(screen.getByRole("button", { name: /account menu/i }));
      expect(screen.getByRole("menuitem", { name: /book appointment/i })).toBeInTheDocument();
    });

    it("dropdown contains a 'Sign out' button", () => {
      renderHeader("fake-token");
      fireEvent.click(screen.getByRole("button", { name: /account menu/i }));
      expect(screen.getByRole("menuitem", { name: /sign out/i })).toBeInTheDocument();
    });

    it("clicking outside the dropdown closes it", () => {
      renderHeader("fake-token");
      const avatarButton = screen.getByRole("button", { name: /account menu/i });
      fireEvent.click(avatarButton);
      expect(avatarButton).toHaveAttribute("aria-expanded", "true");
      fireEvent.mouseDown(document.body);
      expect(avatarButton).toHaveAttribute("aria-expanded", "false");
    });

    it("pressing Escape closes the dropdown", () => {
      renderHeader("fake-token");
      const avatarButton = screen.getByRole("button", { name: /account menu/i });
      fireEvent.click(avatarButton);
      expect(avatarButton).toHaveAttribute("aria-expanded", "true");
      fireEvent.keyDown(document, { key: "Escape" });
      expect(avatarButton).toHaveAttribute("aria-expanded", "false");
    });
  });

  // LP3: at 200% text on a 320px screen the nav ran 233px past the screen. The row and the nav now wrap; the
  // reflow itself is pinned in e2e/reflow-200-text.spec.ts (jsdom has no layout).
  describe("wrapping (200% text)", () => {
    it("lets the header row and the nav wrap", () => {
      renderHeader(null);
      const nav = screen.getByRole("navigation", { name: "Site navigation" });
      expect(nav.className).toMatch(/\bflex-wrap\b/);
      expect(nav.parentElement?.className).toMatch(/\bflex-wrap\b/);
    });

    it("keeps every signed-out link's name and destination", () => {
      renderHeader(null);
      const nav = screen.getByRole("navigation", { name: "Site navigation" });
      const links = Array.from(nav.querySelectorAll("a")).map((a) => [a.textContent?.trim(), a.getAttribute("href")]);
      expect(links).toEqual([
        ["Discover", "/discover"],
        ["Sign in", "/login"],
        ["Sign up", "/client-register"],
        ["For studios", "/features"],
      ]);
    });
  });

  describe("accessibility", () => {
    it("header element has aria-label='Site header'", () => {
      renderHeader(null);
      expect(screen.getByLabelText("Site header")).toBeInTheDocument();
    });

    it("nav has aria-label='Site navigation'", () => {
      renderHeader(null);
      expect(screen.getByLabelText("Site navigation")).toBeInTheDocument();
    });

    it("dropdown has role='menu' and aria-label='Account options'", () => {
      renderHeader("fake-token");
      fireEvent.click(screen.getByRole("button", { name: /account menu/i }));
      expect(screen.getByRole("menu", { name: /account options/i })).toBeInTheDocument();
    });
  });
});
