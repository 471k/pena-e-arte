import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { StrictMode } from "react";
import { act, render } from "@testing-library/react";
import { AdPixel } from "../AdPixel";
import { saveAdChoice } from "../adConsent";
import { followAdChoice, trackPage } from "../metaPixel";

const { routes } = vi.hoisted(() => ({ routes: { listeners: new Set<() => void>(), pathname: "/pricing" } }));
vi.mock("@/app/router", () => ({
  router: {
    get state() { return { location: { pathname: routes.pathname } }; },
    subscribe: (listener: () => void) => { routes.listeners.add(listener); return () => routes.listeners.delete(listener); },
  },
}));
vi.mock("../metaPixel", () => ({ trackPage: vi.fn(), followAdChoice: vi.fn() }));

beforeEach(() => { routes.listeners.clear(); routes.pathname = "/pricing"; vi.clearAllMocks(); });
afterEach(() => { vi.unstubAllEnvs(); document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0"; });

describe("AdPixel", () => {
  it("without a pixel id it asks nothing and listens to nothing", () => {
    const { container } = render(<AdPixel />);
    act(() => saveAdChoice("allow"));
    expect(container).toBeEmptyDOMElement();
    expect(routes.listeners.size).toBe(0);
    expect(trackPage).not.toHaveBeenCalled();
    expect(followAdChoice).not.toHaveBeenCalled();
  });

  it("follows the route and the answer, and stops when it goes", () => {
    vi.stubEnv("VITE_META_PIXEL_ID", "123456789012345");
    const { unmount } = render(<StrictMode><AdPixel /></StrictMode>);
    expect(routes.listeners.size).toBe(1);
    expect(trackPage).toHaveBeenLastCalledWith("/pricing");

    routes.pathname = "/faq";
    routes.listeners.forEach((listener) => listener());
    expect(trackPage).toHaveBeenLastCalledWith("/faq");

    vi.mocked(followAdChoice).mockClear();
    act(() => saveAdChoice("essential"));
    expect(followAdChoice).toHaveBeenCalledOnce();

    unmount();
    act(() => saveAdChoice("allow"));
    expect(routes.listeners.size).toBe(0);
    expect(followAdChoice).toHaveBeenCalledOnce();
  });
});
