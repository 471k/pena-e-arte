import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// PAGES-ON-DEMAND: after a deploy an open tab can't fetch the next page's code, and reloads itself once.
// The module remembers that a reload has started, so each test gets a fresh copy of it, as a reloaded page does.
async function freshModule() {
  vi.resetModules();
  return import("../chunkReload");
}

const reload = vi.fn<() => void>();
const assign = vi.fn<(url: string) => void>();

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  sessionStorage.clear();
  reload.mockReset();
  assign.mockReset();
  vi.stubGlobal("location", { pathname: "/pricing", search: "?plan=pro", reload, assign });
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("reloadForNewBuild", () => {
  it("opens the page that was being opened, not the one being left", async () => {
    const { reloadForNewBuild, isReloading } = await freshModule();
    expect(isReloading()).toBe(false);
    reloadForNewBuild("/discover?tab=studios");
    expect(assign).toHaveBeenCalledExactlyOnceWith("/discover?tab=studios");
    expect(reload).not.toHaveBeenCalled();
    expect(isReloading()).toBe(true);
  });

  it.each([[null], ["/pricing?plan=pro"], ["/pricing?plan=pro#faq"]])("reloads the open page when the next one is %s", async (next) => {
    const { reloadForNewBuild } = await freshModule();
    reloadForNewBuild(next);
    expect(reload).toHaveBeenCalledOnce();
    expect(assign).not.toHaveBeenCalled();
  });

  it("reloads once, not twice, for several failures of one page load", async () => {
    const { reloadForNewBuild } = await freshModule();
    reloadForNewBuild(null);
    vi.advanceTimersByTime(61_000);
    reloadForNewBuild(null);
    expect(reload).toHaveBeenCalledOnce();
  });

  it("does not reload again within a minute, and does after it", async () => {
    (await freshModule()).reloadForNewBuild(null);
    expect(reload).toHaveBeenCalledTimes(1);

    vi.advanceTimersByTime(59_000);
    const afterReload = await freshModule();
    afterReload.reloadForNewBuild(null);
    expect(reload).toHaveBeenCalledTimes(1);
    expect(afterReload.isReloading()).toBe(false);

    vi.advanceTimersByTime(2_000);
    (await freshModule()).reloadForNewBuild(null);
    expect(reload).toHaveBeenCalledTimes(2);
  });

  it("does not reload without storage: nothing would stop a loop", async () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new Error("blocked"); });
    (await freshModule()).reloadForNewBuild(null);
    expect(reload).not.toHaveBeenCalled();
  });

  it("does not reload offline: the page that is open would be lost", async () => {
    vi.spyOn(navigator, "onLine", "get").mockReturnValue(false);
    (await freshModule()).reloadForNewBuild(null);
    expect(reload).not.toHaveBeenCalled();
  });
});

describe("prefetchPage", () => {
  it("never reloads the page for a fetch nobody asked for, and swallows its failure", async () => {
    const { prefetchPage, reloadForNewBuild } = await freshModule();
    let fail: (reason: Error) => void = () => undefined;
    prefetchPage(() => new Promise((_resolve, reject) => { fail = reject; }));
    reloadForNewBuild(null); // Vite reports the failure before the import rejects.
    expect(reload).not.toHaveBeenCalled();

    fail(new Error("404"));
    await vi.waitFor(() => {
      reloadForNewBuild(null); // The prefetch is over: a page somebody opens counts again.
      expect(reload).toHaveBeenCalledOnce();
    });
  });
});
