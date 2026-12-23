import { createRef } from "react";
import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { StatusMessage } from "@/shared/components/ui/status-message";

describe("StatusMessage", () => {
  it.each([
    ["error", "alert"], ["wait", "status"], ["info", "status"], ["success", "status"],
  ] as const)("%s is a %s: only an error interrupts a screen reader", (kind, role) => {
    render(<StatusMessage kind={kind}>Words</StatusMessage>);
    expect(screen.getByRole(role)).toHaveTextContent("Words");
  });

  it("the kind is told by an icon as well as a colour, and the icon isn't read out", () => {
    const icons = (["error", "wait", "info", "success"] as const).map((kind) => {
      const { container, unmount } = render(<StatusMessage kind={kind}>Words</StatusMessage>);
      const svg = container.querySelector("svg");
      expect(svg).toHaveAttribute("aria-hidden", "true");
      const drawing = svg?.innerHTML;
      unmount();
      return drawing;
    });
    expect(new Set(icons).size).toBe(4);
  });

  it("can take the focus from a form without being a Tab stop", () => {
    const ref = createRef<HTMLDivElement>();
    render(<StatusMessage ref={ref} id="m" kind="error">Words</StatusMessage>);
    ref.current?.focus();
    expect(screen.getByRole("alert")).toHaveFocus();
    expect(screen.getByRole("alert")).toHaveAttribute("tabindex", "-1");
    expect(screen.getByRole("alert")).toHaveAttribute("id", "m");
  });
});
