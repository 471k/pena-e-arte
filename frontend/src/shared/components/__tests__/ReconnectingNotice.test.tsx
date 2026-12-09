import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/react";
import { ReconnectingNotice } from "../ReconnectingNotice";

describe("ReconnectingNotice (RT3)", () => {
  it("renders nothing while the connection is fine", () => {
    const { container } = render(<ReconnectingNotice visible={false} />);
    expect(container).toBeEmptyDOMElement();
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("shows a quiet status, announced politely, when the connection has been down for a while", () => {
    render(<ReconnectingNotice visible />);
    expect(screen.getByRole("status")).toHaveTextContent("Reconnecting…");
  });

  it("never blocks the page: it takes no clicks and holds nothing focusable", () => {
    render(<ReconnectingNotice visible />);
    const notice = screen.getByRole("status");
    expect(notice).toHaveClass("pointer-events-none", "fixed");
    expect(notice.querySelector("button, a, input, [tabindex]")).toBeNull();
  });

  it("is gone again once the connection is back", () => {
    const { rerender } = render(<ReconnectingNotice visible />);
    rerender(<ReconnectingNotice visible={false} />);
    expect(screen.queryByText("Reconnecting…")).not.toBeInTheDocument();
  });
});
