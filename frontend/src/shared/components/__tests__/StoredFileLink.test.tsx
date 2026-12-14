import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, createEvent, fireEvent, render, screen } from "@testing-library/react";
import { toast } from "sonner";
import { StoredFileLink } from "../StoredFileLink";

vi.mock("sonner", () => ({ toast: { info: vi.fn() } }));

const SIGNED = "https://s.test/a.jpg?X-Amz-Expires=900&X-Amz-Signature=abc";

beforeEach(() => { vi.useFakeTimers(); });
afterEach(() => { cleanup(); vi.useRealTimers(); vi.clearAllMocks(); });

/** Clicks the link and says whether the browser would have followed it. */
function clickOpens(): boolean {
  const link = screen.getByRole("link");
  const click = createEvent.click(link);
  fireEvent(link, click);
  return !click.defaultPrevented;
}

describe("StoredFileLink", () => {
  it("opens a signed link in a new tab while it still works", () => {
    render(<StoredFileLink href={SIGNED}>Photo</StoredFileLink>);
    expect(screen.getByRole("link")).toHaveAttribute("target", "_blank");
    expect(screen.getByRole("link")).toHaveAttribute("rel", "noopener noreferrer");
    vi.advanceTimersByTime(899_000);
    expect(clickOpens()).toBe(true);
    expect(toast.info).not.toHaveBeenCalled();
  });

  it("stops an expired link and asks for a new one", () => {
    const onExpired = vi.fn();
    render(<StoredFileLink href={SIGNED} onExpired={onExpired}>Photo</StoredFileLink>);
    vi.advanceTimersByTime(901_000);
    expect(clickOpens()).toBe(false);
    expect(onExpired).toHaveBeenCalledTimes(1);
    expect(toast.info).toHaveBeenCalledWith(expect.stringMatching(/getting a new one/i));
  });

  it("without a way to refresh it says to reload the page", () => {
    render(<StoredFileLink href={SIGNED}>Photo</StoredFileLink>);
    vi.advanceTimersByTime(901_000);
    expect(clickOpens()).toBe(false);
    expect(toast.info).toHaveBeenCalledWith(expect.stringMatching(/reload the page/i));
  });

  it("a new link starts its own time", () => {
    const { rerender } = render(<StoredFileLink href={SIGNED}>Photo</StoredFileLink>);
    vi.advanceTimersByTime(901_000);
    rerender(<StoredFileLink href={`${SIGNED}2`}>Photo</StoredFileLink>);
    expect(clickOpens()).toBe(true);
  });

  it("a public link never expires", () => {
    render(<StoredFileLink href="https://s.test/a.jpg">Photo</StoredFileLink>);
    vi.advanceTimersByTime(24 * 3_600_000);
    expect(clickOpens()).toBe(true);
  });
});
