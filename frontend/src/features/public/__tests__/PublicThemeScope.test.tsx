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

  // 7 Dec 2026: sign-in, client sign-up and the payment return page joined when their raw violet classes became
  // tokens. Outside a scope the tokens are near-black, so their brand buttons would have turned black.
  it.each([
    "/discover", "/s/:slug", "/artist/:slug", "/login", "/client-register", "/payment-result",
  ])("the %s route renders inside the scope", (path) => {
    const route = routes.find((r) => r.path === path);
    expect(route).toBeDefined();
    expect((route!.element as { type: unknown }).type).toBe(PublicThemeScope);
  });
});
