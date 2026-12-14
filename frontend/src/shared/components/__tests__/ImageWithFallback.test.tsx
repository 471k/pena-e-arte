import { afterEach, describe, expect, it } from "vitest";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { ImageWithFallback } from "../ImageWithFallback";

afterEach(cleanup);

describe("ImageWithFallback", () => {
  it("shows the placeholder when the image fails, and tries again when it gets a new link", () => {
    const { container, rerender } = render(<ImageWithFallback src="https://s.test/a.jpg?s=1" alt="Rose" />);
    fireEvent.error(screen.getByRole("img", { name: "Rose" }));
    expect(container.querySelector("img")).toBeNull();
    expect(screen.getByRole("img", { name: "Rose" })).toBeInTheDocument();

    rerender(<ImageWithFallback src="https://s.test/a.jpg?s=2" alt="Rose" />);
    expect(container.querySelector("img")).toHaveAttribute("src", "https://s.test/a.jpg?s=2");
  });
});
