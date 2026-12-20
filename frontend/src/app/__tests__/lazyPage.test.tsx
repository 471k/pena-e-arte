import type { ReactElement } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { createMemoryRouter, Outlet, RouterProvider, type RouteObject } from "react-router-dom";
import { ErrorBoundary } from "@/shared/components/ErrorBoundary";
import { lazyPage, PageLoadError } from "../lazyPage";
import { NavigationProgress } from "../NavigationProgress";
import { RouteError } from "../RouteError";

const { isReloading } = vi.hoisted(() => ({ isReloading: vi.fn(() => false) }));
vi.mock("../chunkReload", () => ({ isReloading }));

const PricePage = (): ReactElement => <h1>Prices</h1>;
const BrokenPage = (): ReactElement => { throw new Error("boom"); };

/** A page whose code arrives when the test says so. */
function pending() {
  let arrive: () => void = () => undefined;
  const load = (): Promise<{ PricePage: typeof PricePage }> =>
    new Promise((resolve) => { arrive = () => resolve({ PricePage }); });
  return { load, arrive: () => arrive() };
}

function renderRoutes(children: RouteObject[], at: string) {
  const router = createMemoryRouter(
    [{ element: <><NavigationProgress /><Outlet /></>, errorElement: <RouteError />, children }],
    { initialEntries: [at] },
  );
  render(<ErrorBoundary><RouterProvider router={router} /></ErrorBoundary>);
  return router;
}

afterEach(() => {
  isReloading.mockReturnValue(false);
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

describe("lazyPage", () => {
  it("resolves the named page", async () => {
    const { lazy } = lazyPage(() => Promise.resolve({ PricePage, OtherPage: () => <h1>Other</h1> }), "PricePage");
    const { Component } = await lazy();
    render(<Component />);
    expect(screen.getByRole("heading", { name: "Prices" })).toBeInTheDocument();
  });

  it("gives the page its own error boundary: when it crashes, the layout around it stays", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    renderRoutes([{
      element: <><nav>Menu</nav><Outlet /></>,
      children: [{ path: "/", ...lazyPage(() => Promise.resolve({ BrokenPage }), "BrokenPage") }],
    }], "/");
    expect(await screen.findByText("Something went wrong")).toBeInTheDocument();
    expect(screen.getByText("Menu")).toBeInTheDocument();
  });

  it("puts the wrapper around the page, and around what shows while the page is on its way", async () => {
    const page = pending();
    const wrap = (inner: ReactElement): ReactElement => <section data-testid="scope">{inner}</section>;
    renderRoutes([{ path: "/", ...lazyPage(page.load, "PricePage", wrap) }], "/");
    expect(screen.getByTestId("scope")).toContainElement(screen.getByTestId("page-fallback"));
    page.arrive();
    const heading = await screen.findByRole("heading", { name: "Prices" });
    expect(screen.getByTestId("scope")).toContainElement(heading);
    expect(screen.queryByTestId("page-fallback")).not.toBeInTheDocument();
  });
});

describe("first load of a page", () => {
  it("says Loading… only when it takes a moment, with the layout around it already there", async () => {
    renderRoutes([{
      element: <><nav>Menu</nav><Outlet /></>,
      children: [{ path: "/", ...lazyPage(pending().load, "PricePage") }],
    }], "/");
    expect(screen.getByText("Menu")).toBeInTheDocument();
    expect(screen.queryByText("Loading…")).not.toBeInTheDocument();
    expect(await screen.findByText("Loading…")).toBeInTheDocument();
  });
});

describe("going to a page whose code has to be fetched", () => {
  it("keeps the open page, shows the bar and says so, and both go when the page is there", async () => {
    const page = pending();
    const router = renderRoutes([{ path: "/", element: <h1>Home</h1> }, { path: "/prices", ...lazyPage(page.load, "PricePage") }], "/");
    void router.navigate("/prices");
    expect(await screen.findByText("Loading page…")).toHaveAttribute("role", "status");
    expect(screen.getByTestId("navigation-progress")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Home" })).toBeInTheDocument();

    page.arrive();
    expect(await screen.findByRole("heading", { name: "Prices" })).toBeInTheDocument();
    expect(screen.queryByTestId("navigation-progress")).not.toBeInTheDocument();
    expect(screen.queryByText("Loading page…")).not.toBeInTheDocument();
  });
});

describe("a page whose code can't be fetched", () => {
  function failToLoad() {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    const router = renderRoutes([
      { path: "/", element: <h1>Home</h1> },
      { path: "/prices", ...lazyPage<"PricePage">(() => Promise.reject(new TypeError("Failed to fetch")), "PricePage") },
    ], "/");
    void router.navigate("/prices");
  }

  it("says a new version is out, and Reload reloads", async () => {
    const reload = vi.fn<() => void>();
    vi.stubGlobal("location", { ...window.location, reload });
    failToLoad();
    expect(await screen.findByRole("heading", { name: "A new version of TattooOS is out." })).toBeInTheDocument();
    expect(screen.queryByText("Something went wrong")).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Reload" }));
    expect(reload).toHaveBeenCalledOnce();
  });

  it("says you're offline when that is why", async () => {
    vi.spyOn(navigator, "onLine", "get").mockReturnValue(false);
    failToLoad();
    expect(await screen.findByRole("heading", { name: "You're offline." })).toBeInTheDocument();
  });

  it("any other fault still gets the usual error screen", async () => {
    vi.spyOn(console, "error").mockImplementation(() => undefined);
    renderRoutes([{ path: "/", element: <BrokenPage /> }], "/");
    expect(await screen.findByText("Something went wrong")).toBeInTheDocument();
    expect(screen.queryByText("A new version of TattooOS is out.")).not.toBeInTheDocument();
  });

  it("waits for the reload that is on its way, and fails only if the reload doesn't come", async () => {
    vi.useFakeTimers();
    isReloading.mockReturnValue(true);
    const { lazy } = lazyPage<"PricePage">(() => Promise.reject(new Error("404")), "PricePage");
    const failed = vi.fn<(reason: unknown) => void>();
    void lazy().catch(failed);
    await vi.advanceTimersByTimeAsync(4_900);
    expect(failed).not.toHaveBeenCalled();
    await vi.advanceTimersByTimeAsync(200);
    expect(failed).toHaveBeenCalledExactlyOnceWith(expect.any(PageLoadError));
  });
});
