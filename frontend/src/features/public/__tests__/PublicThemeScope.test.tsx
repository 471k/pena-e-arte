import type { ReactElement } from "react";
import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { PublicThemeScope } from "../components/PublicThemeScope";
import { routes } from "@/app/router";

// FU8: the public pages outside PublicContentLayout carry the same brand-accent scope, on a wrapper that draws no box.
describe("PublicThemeScope", () => {
  it("scopes its children with data-theme=public and adds no box of its own", () => {
    render(<PublicThemeScope><p>Hello</p></PublicThemeScope>);
    const scope = screen.getByText("Hello").parentElement!;
    expect(scope).toHaveAttribute("data-theme", "public");
    expect(scope).toHaveClass("contents");
  });

  it("scopes its children with data-theme=public-ink when asked, still with no box (REDESIGN-INK)", () => {
    render(<PublicThemeScope theme="public-ink"><p>Ink</p></PublicThemeScope>);
    const scope = screen.getByText("Ink").parentElement!;
    expect(scope).toHaveAttribute("data-theme", "public-ink");
    expect(scope).toHaveClass("contents");
  });

  // 7 Dec 2026: sign-in, client sign-up and the payment return page joined when their raw violet classes became
  // tokens. Outside a scope the tokens are near-black, so their brand buttons would have turned black.
  // The ink routes: /discover (REDESIGN-INK, 18 Dec 2026), /register (20 Dec 2026), the other account pages
  // (ACCOUNT-PAGES, 23 Dec 2026) and the studio and artist pages (STUDIO-ARTIST-BOOK, 23 Dec 2026). The others keep "public".
  it.each([
    ["/discover", "public-ink"], ["/register", "public-ink"], ["/login", "public-ink"], ["/client-register", "public-ink"],
    ["/forgot-password", "public-ink"], ["/reset-password", "public-ink"], ["/verify-email", "public-ink"],
    ["/confirm-change-email", "public-ink"], ["/s/:slug", "public-ink"], ["/artist/:slug", "public-ink"], ["/payment-result", undefined],
  ] as const)("the %s route renders inside the scope (theme %s)", async (path, theme) => {
    const route = routes.find((r) => r.path === path);
    expect(route).toBeDefined();
    // PAGES-ON-DEMAND: the page is fetched when the route opens, and comes as ErrorBoundary > scope > page. What shows
    // until then is in the scope too, so the page doesn't change colour when it arrives.
    const { Component } = await (route!.lazy as () => Promise<{ Component: () => ReactElement<{ children: ReactElement }> }>)();
    for (const scope of [Component().props.children, route!.hydrateFallbackElement]) {
      const element = scope as ReactElement<{ theme?: string }>;
      expect(element.type).toBe(PublicThemeScope);
      expect(element.props.theme).toBe(theme);
    }
  });
});
