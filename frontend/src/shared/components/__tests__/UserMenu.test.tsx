import { describe, it, expect, vi, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import authReducer from "@/features/auth/authSlice";
import { UserMenu } from "../UserMenu";

function makeStore(role: "admin" | "owner" = "admin") {
  return configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      auth: {
        user: { id: "u1", email: "test@test.com", name: "Gabriel" },
        token: "tok",
        tenantId: null,
        role,
        pendingReferralCode: null, impersonation: null,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

function renderMenu(onLogout = vi.fn()) {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter>
        <UserMenu onLogout={onLogout} />
      </MemoryRouter>
    </Provider>,
  );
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
    await user.click(screen.getByRole("button", { name: /user menu$/i }));
    const panel = screen.getByRole("button", { name: /log out/i }).closest("div.absolute")!;
    expect(panel.className).toContain("max-w-[calc(100vw-32px)]");
  });

  it("shows the studio-and-role line it is given at the top, and nothing extra without it (S08)", async () => {
    const user = userEvent.setup();
    const { unmount } = render(
      <Provider store={makeStore()}><MemoryRouter><UserMenu onLogout={vi.fn()} context={<span>Tinta &amp; Alma · Owner</span>} /></MemoryRouter></Provider>,
    );
    await user.click(screen.getByRole("button", { name: /user menu$/i }));
    expect(screen.getByText("Tinta & Alma · Owner")).toBeInTheDocument();
    unmount();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu$/i }));
    expect(screen.queryByText(/·/)).toBeNull();
  });

  it("WCAG 2.5.3: the button's name carries the name and role it shows, in order, then says it is the user menu", () => {
    renderMenu();
    const button = screen.getByRole("button", { name: /user menu$/i });
    expect(button).toHaveAccessibleName("Gabriel, Admin, user menu");
    // The visible text is exactly the name then the role (the initial is drawn, see InitialsGlyph, so it is no text).
    // Read as one string, the way a name-from-text check reads it: the two words must stay two words.
    expect((button.textContent ?? "").trim()).toBe("Gabriel Admin");
  });

  it("renders the user display name", () => {
    renderMenu();
    expect(screen.getByText("Gabriel")).toBeInTheDocument();
  });

  it("chevron does NOT have opacity-50 class (contrast fix)", () => {
    renderMenu();
    // The ChevronDown SVG is inside the trigger button.
    // SVG elements expose `className` as an SVGAnimatedString, not a plain
    // string, so read the class attribute directly to avoid that footgun.
    const btn = screen.getByRole("button", { name: /user menu/i });
    const svg = btn.querySelector("svg");
    expect(svg?.getAttribute("class")).not.toMatch(/opacity-50/);
  });

  it("chevron has text-muted-foreground/70 class for legible contrast", () => {
    renderMenu();
    const btn = screen.getByRole("button", { name: /user menu/i });
    const svg = btn.querySelector("svg");
    // Tailwind generates the class as text-muted-foreground\/70 in the DOM
    expect(svg?.getAttribute("class")).toMatch(/muted-foreground/);
  });

  it("opens menu on click", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(screen.getByRole("button", { name: /log out/i })).toBeInTheDocument();
  });

  it("closes menu on Escape key", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(screen.getByRole("button", { name: /log out/i })).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("button", { name: /log out/i })).not.toBeInTheDocument();
  });

  it("closes menu on outside click", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    await user.click(document.body);
    expect(screen.queryByRole("button", { name: /log out/i })).not.toBeInTheDocument();
  });

  it("calls onLogout when Log out is clicked", async () => {
    const onLogout = vi.fn();
    const user = userEvent.setup();
    renderMenu(onLogout);
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    await user.click(screen.getByRole("button", { name: /log out/i }));
    expect(onLogout).toHaveBeenCalledOnce();
  });

  it("links to /account/change-password", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(screen.getByRole("link", { name: /change password/i }))
      .toHaveAttribute("href", "/account/change-password");
  });

  it("links to /account/change-email", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(screen.getByRole("link", { name: /change email/i }))
      .toHaveAttribute("href", "/account/change-email");
  });

  it("links to /account/devices (PB3: signed-in devices)", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(screen.getByRole("link", { name: "Signed-in devices" }))
      .toHaveAttribute("href", "/account/devices");
  });

  it("closes menu when Change email is clicked", async () => {
    const user = userEvent.setup();
    renderMenu();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    await user.click(screen.getByRole("link", { name: /change email/i }));
    expect(screen.queryByRole("link", { name: /change email/i })).not.toBeInTheDocument();
  });
});
