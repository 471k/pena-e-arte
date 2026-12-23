import { describe, it, expect } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import authReducer from "@/features/auth/authSlice";
import { ClientPageHeader } from "../components/ClientPageHeader";

// The header of a studio's page, an artist's page and the signed-out booking form. At which width and text size it wraps
// and lets go of the top is e2e/public-page-breakpoints.spec.ts: jsdom has no container queries.
function renderHeader(token: string | null) {
  const store = configureStore({
    reducer: { auth: authReducer },
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    preloadedState: { auth: { user: null, token, tenantId: null, role: null } as any },
  });
  render(<Provider store={store}><MemoryRouter><ClientPageHeader /></MemoryRouter></Provider>);
}

const links = () => within(screen.getByRole("navigation", { name: "Site navigation" })).getAllByRole("link");

describe("ClientPageHeader", () => {
  it("signed out: Discover, Sign in, Sign up and For studios, in that order", () => {
    renderHeader(null);
    expect(links().map((l) => [l.textContent, l.getAttribute("href")])).toEqual([
      ["Discover", "/discover"], ["Sign in", "/login"], ["Sign up", "/client-register"], ["For studios", "/features"],
    ]);
  });

  it("leaves Sign up to the sign-in page on a phone (S4)", () => {
    renderHeader(null);
    expect(screen.getByRole("link", { name: "Sign up" })).toHaveClass("hidden", "@min-[40rem]:inline-flex");
  });

  it("the violet belongs to the page's Book button: For studios is an outline", () => {
    renderHeader(null);
    expect(screen.getByRole("link", { name: "For studios" }).className).not.toMatch(/primary/);
  });

  it("signed in: Discover and the account menu", () => {
    renderHeader("a-token");
    expect(links()[0]).toHaveTextContent("Discover");
    expect(screen.getByRole("button", { name: /account menu/i })).toBeInTheDocument();
    for (const name of ["Sign in", "Sign up", "For studios"]) expect(screen.queryByRole("link", { name })).not.toBeInTheDocument();
  });

  it("every link is at least 44px high", () => {
    renderHeader(null);
    for (const link of links()) expect(link).toHaveClass("min-h-11");
  });
});
