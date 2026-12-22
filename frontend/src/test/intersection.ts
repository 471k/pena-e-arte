import { act } from "@testing-library/react";

/**
 * jsdom has no layout, so nothing in it is ever on screen. This stand-in for IntersectionObserver lets a test say what
 * is: `visible` answers for an element when it is first observed, and `show` changes the answer later, as a scroll would.
 */
export function fakeIntersectionObserver(visible: (el: Element) => boolean) {
  const observers = new Set<{ callback: IntersectionObserverCallback; elements: Set<Element>; self: IntersectionObserver }>();
  const entry = (target: Element, isIntersecting: boolean) => ({ target, isIntersecting }) as IntersectionObserverEntry;

  class FakeIntersectionObserver implements IntersectionObserver {
    readonly root = null;
    readonly rootMargin = "0px";
    readonly scrollMargin = "0px";
    readonly thresholds = [0];
    private readonly record;
    constructor(callback: IntersectionObserverCallback) {
      this.record = { callback, elements: new Set<Element>(), self: this as IntersectionObserver };
      observers.add(this.record);
    }
    observe(el: Element) {
      this.record.elements.add(el);
      this.record.callback([entry(el, visible(el))], this);
    }
    unobserve(el: Element) { this.record.elements.delete(el); }
    disconnect() { observers.delete(this.record); }
    takeRecords() { return []; }
  }

  return {
    FakeIntersectionObserver,
    /** The element comes into view, or leaves it. */
    show(matches: (el: Element) => boolean, isIntersecting: boolean) {
      act(() => {
        for (const o of [...observers]) {
          for (const el of o.elements) if (matches(el)) o.callback([entry(el, isIntersecting)], o.self);
        }
      });
    },
  };
}
