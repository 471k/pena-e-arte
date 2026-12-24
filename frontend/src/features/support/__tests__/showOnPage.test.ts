import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { SHOWN_FOR_MS, showOnPage } from "../showOnPage";

const shown = (): Element[] => Array.from(document.querySelectorAll("[data-support-shown]"));
/** jsdom lays nothing out, so a control says itself whether it can be seen. */
function control(target: string, visible = true): HTMLButtonElement {
  const button = document.createElement("button");
  button.dataset.supportTarget = target;
  button.getClientRects = () => (visible ? [new DOMRect(0, 0, 10, 10)] : []) as unknown as DOMRectList;
  document.body.append(button);
  return button;
}
let reducedMotion: boolean;

beforeEach(() => {
  vi.useFakeTimers();
  reducedMotion = false;
  vi.stubGlobal("matchMedia", (query: string) => ({ matches: query.includes("reduced-motion") && reducedMotion }));
});
afterEach(() => { vi.runAllTimers(); vi.useRealTimers(); vi.unstubAllGlobals(); document.body.replaceChildren(); });

describe("Show me", () => {
  it("outlines the control once the page has it, for six seconds", () => {
    showOnPage("add-client", () => false, vi.fn());
    vi.advanceTimersByTime(1_000);
    expect(shown()).toEqual([]);

    const button = control("add-client");
    const scroll = vi.spyOn(button, "scrollIntoView");
    vi.advanceTimersToNextTimer();
    expect(shown()).toEqual([button]);
    expect(scroll).toHaveBeenCalledWith({ block: "center", behavior: "instant" });

    vi.advanceTimersByTime(SHOWN_FOR_MS - 1);
    expect(shown()).toEqual([button]);
    vi.advanceTimersByTime(1);
    expect(shown()).toEqual([]);
  });

  it("nothing moves for someone who asked for less motion", () => {
    reducedMotion = true;
    const button = control("add-client");
    button.animate = vi.fn();
    showOnPage("add-client", () => false, vi.fn());
    vi.advanceTimersByTime(200);
    expect(shown()).toEqual([button]);
    expect(button.animate).not.toHaveBeenCalled();
  });

  it("takes the one that can be seen when a page has two", () => {
    control("add-design", false);
    const visible = control("add-design");
    showOnPage("add-design", () => false, vi.fn());
    vi.advanceTimersByTime(200);
    expect(shown()).toEqual([visible]);
  });

  it("moves to the button that takes its place, as when a list turns out to be empty", () => {
    const inTheHeader = control("add-client");
    showOnPage("add-client", () => false, vi.fn());
    vi.advanceTimersByTime(200);
    expect(shown()).toEqual([inTheHeader]);

    inTheHeader.remove();
    const inTheMiddle = control("add-client");
    vi.advanceTimersByTime(200);
    expect(shown()).toEqual([inTheMiddle]);
    vi.advanceTimersByTime(SHOWN_FOR_MS);
    expect(shown()).toEqual([]);
  });

  it("does nothing when the control never comes, also not when it comes much later", () => {
    const uncover = vi.fn();
    showOnPage("add-client", () => true, uncover);
    vi.advanceTimersByTime(10_000);
    control("add-client");
    vi.advanceTimersByTime(10_000);
    expect(shown()).toEqual([]);
    expect(uncover).not.toHaveBeenCalled();
  });

  it("the window goes only when it lies over the control", () => {
    control("add-client");
    const uncover = vi.fn();
    showOnPage("add-client", () => false, uncover);
    vi.advanceTimersByTime(200);
    expect(uncover).not.toHaveBeenCalled();
    showOnPage("add-client", () => true, uncover);
    vi.advanceTimersByTime(200);
    expect(uncover).toHaveBeenCalledOnce();
  });

  it("a second one ends the first", () => {
    control("a");
    const b = control("b");
    showOnPage("a", () => false, vi.fn());
    vi.advanceTimersByTime(200);
    showOnPage("b", () => false, vi.fn());
    vi.advanceTimersByTime(200);
    expect(shown()).toEqual([b]);
  });
});
