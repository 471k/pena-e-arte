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
  // REDESIGN-INK D1 (18 Dec 2026): /discover is the only route in the ink variant; the others keep "public".
  it.each([
    ["/discover", "public-ink"], ["/s/:slug", undefined], ["/artist/:slug", undefined], ["/login", undefined],
    ["/client-register", undefined], ["/payment-result", undefined],
  ] as const)("the %s route renders inside the scope (theme %s)", (path, theme) => {
    const route = routes.find((r) => r.path === path);
    expect(route).toBeDefined();
    const element = route!.element as { type: unknown; props: { theme?: string } };
    expect(element.type).toBe(PublicThemeScope);
    expect(element.props.theme).toBe(theme);
  });
});
