import { describe, it, expect, afterEach, vi } from "vitest";
import { renderHook, act } from "@testing-library/react";
import {
  COLOR_SCHEME_KEY, apply, read, write, setColorScheme, useColorScheme, resetColorSchemeForTests,
} from "../colorScheme";

// A controllable prefers-color-scheme, with change listeners like the real MediaQueryList.
function fakeDevice(dark: boolean) {
  const listeners = new Set<() => void>();
  const mql = {
    get matches() { return dark; },
    media: "(prefers-color-scheme: dark)",
    addEventListener: (_: string, l: () => void) => listeners.add(l),
    removeEventListener: (_: string, l: () => void) => listeners.delete(l),
  };
  vi.stubGlobal("matchMedia", vi.fn(() => mql));
  return { set(next: boolean) { dark = next; for (const l of listeners) l(); } };
}

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  localStorage.clear();
  document.documentElement.removeAttribute("data-color-scheme");
  document.documentElement.style.colorScheme = "";
  resetColorSchemeForTests();
});

describe("colorScheme: read / write / apply (3.1)", () => {
  it("reads Device when nothing, or something unknown, is stored", () => {
    expect(read()).toBe("device");
    localStorage.setItem(COLOR_SCHEME_KEY, "sepia");
    expect(read()).toBe("device");
  });

  it("writes light and dark, and Device removes the key", () => {
    write("dark");
    expect(localStorage.getItem(COLOR_SCHEME_KEY)).toBe("dark");
    expect(read()).toBe("dark");
    write("device");
    expect(localStorage.getItem(COLOR_SCHEME_KEY)).toBeNull();
  });

  it("storage failure means Device, and a refused write says so", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new Error("blocked"); });
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new Error("blocked"); });
    expect(read()).toBe("device");
    expect(write("dark")).toBe(false);
  });

  it("apply sets the attribute and color-scheme for a choice, and clears the attribute for Device", () => {
    const root = document.documentElement;
    apply("dark");
    expect(root.getAttribute("data-color-scheme")).toBe("dark");
    expect(root.style.colorScheme).toBe("dark");
    apply("light");
    expect(root.getAttribute("data-color-scheme")).toBe("light");
    expect(root.style.colorScheme).toBe("light");
    apply("device");
    expect(root.hasAttribute("data-color-scheme")).toBe(false);
    expect(root.style.colorScheme).toBe("light dark");
  });
});

describe("useColorScheme (3.1)", () => {
  it("Device follows the device's setting, live", () => {
    const device = fakeDevice(false);
    const { result } = renderHook(() => useColorScheme());
    expect(result.current).toMatchObject({ choice: "device", effective: "light" });
    act(() => device.set(true));
    expect(result.current.effective).toBe("dark");
  });

  it("a choice wins over the device, and setChoice applies and remembers it", () => {
    fakeDevice(true);
    const { result } = renderHook(() => useColorScheme());
    act(() => result.current.setChoice("light"));
    expect(result.current).toMatchObject({ choice: "light", effective: "light" });
    expect(localStorage.getItem(COLOR_SCHEME_KEY)).toBe("light");
    expect(document.documentElement.getAttribute("data-color-scheme")).toBe("light");
  });

  it("every reader moves together", () => {
    fakeDevice(false);
    const a = renderHook(() => useColorScheme());
    const b = renderHook(() => useColorScheme());
    act(() => setColorScheme("dark"));
    expect(a.result.current.choice).toBe("dark");
    expect(b.result.current.effective).toBe("dark");
  });

  it("starts from the stored choice", () => {
    fakeDevice(false);
    localStorage.setItem(COLOR_SCHEME_KEY, "dark");
    const { result } = renderHook(() => useColorScheme());
    expect(result.current).toMatchObject({ choice: "dark", effective: "dark" });
  });
});
