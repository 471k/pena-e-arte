import { test, expect, type Page } from "@playwright/test";
import { mockApiFallback } from "./helpers";

/**
 * Release gate, 25 Nov (slice 9, §3b): when Google refuses to render its sign-in button (an origin it does not
 * allow, or its service failing), it leaves a 0x0 iframe that is still a Tab stop. Our container used to stay
 * focusable until the 2.5 s render check hid it. This counts Tab stops, rather than reading the code: from the
 * moment the button is rendered until past the deadline, focus "Sign in", press Tab once and record whether focus
 * landed inside our container.
 *
 * Google's script is replaced by a stub so the run is deterministic and needs no network. The stub reproduces what
 * the real refusal state was measured to be (an iframe that is 0x0 and tabbable), and a "rendered" mode sizes it
 * at ~300 ms as production does. The rendered mode is the control: it must find the stop, which proves the probe
 * can see an iframe stop at all, so the refused mode's zero is not a blind spot.
 *
 * 21 Dec: the "needs-visible" mode behaves like Google's real FedCM button in Chrome, which doesn't size its frame
 * inside a `visibility: hidden` or `display: none` container (measured in a real Chrome 158, 20 Dec). The
 * "rendered" stub sized its frame whatever the container looked like, which is how a loading state of `invisible`
 * passed every test while real Chrome visitors only ever saw the failure line.
 */

type Mode = "refused" | "rendered" | "needs-visible";

const STUB = `
(() => {
  const mode = window.__gsiMode;
  window.google = { accounts: { id: {
    initialize() {},
    prompt() {},
    disableAutoSelect() {},
    cancel() {},
    renderButton(container) {
      window.__gsiRenderAt = performance.now();
      const iframe = document.createElement("iframe");
      iframe.title = "Sign in with Google Button";
      iframe.style.cssText = "width:0;height:0;border:0;display:block";
      container.appendChild(iframe);
      if (mode === "rendered") {
        setTimeout(() => { iframe.style.width = "300px"; iframe.style.height = "44px"; }, 300);
      }
      if (mode === "needs-visible") {
        // Like Google's frame, a light document with nothing painted behind its button: on a dark page whose frame
        // isn't color-scheme light, Chrome fills it with an opaque light backdrop (the white bars).
        iframe.srcdoc = '<!doctype html><html style="color-scheme:light"><body style="margin:0"></body></html>';
        // Like the real FedCM button: it sizes its frame only if, when it is ready to draw, the frame is shown.
        setTimeout(() => {
          const shown = getComputedStyle(iframe).visibility !== "hidden" && container.getClientRects().length > 0;
          if (shown) { iframe.style.width = "300px"; iframe.style.height = "44px"; }
        }, 300);
      }
    },
  } } };
})();
`;

interface Sample { t: number; inContainer: boolean }

async function sampleTabStops(page: Page, mode: Mode): Promise<Sample[]> {
  await page.addInitScript((m: Mode) => {
    (window as unknown as { __gsiMode: Mode }).__gsiMode = m;
    localStorage.setItem("cookie-consent", "accepted");
  }, mode);
  await mockApiFallback(page);
  await page.route("https://accounts.google.com/gsi/client**", (route) =>
    route.fulfill({ status: 200, contentType: "application/javascript", body: STUB }),
  );

  await page.goto("/login");
  // Guard against a vacuous pass: if the stub had not loaded before the component mounted, the container would be
  // hidden from the start and there would be nothing to measure.
  await page.waitForFunction(() => typeof (window as unknown as { __gsiRenderAt?: number }).__gsiRenderAt === "number");

  const signIn = page.getByRole("button", { name: /^sign in$/i });
  const samples: Sample[] = [];
  for (;;) {
    await signIn.focus();
    await page.keyboard.press("Tab");
    const sample = await page.evaluate((): Sample => {
      const renderAt = (window as unknown as { __gsiRenderAt: number }).__gsiRenderAt;
      const container = document.querySelector("[data-testid='google-signin-button']");
      const active = document.activeElement;
      return {
        t: Math.round(performance.now() - renderAt),
        inContainer: !!container && !!active && container.contains(active),
      };
    });
    samples.push(sample);
    if (sample.t > 3500) break;
  }
  return samples;
}

test.describe("Google sign-in container: no Tab stop until Google has rendered", () => {
  test("refused: the container is never a Tab stop, including the 2.5 s before the render check", async ({ page }) => {
    const samples = await sampleTabStops(page, "refused");

    // Coverage: the window that used to leak is the first 2.5 s, so there must be samples early and across it.
    expect(samples[0].t, "first sample soon after renderButton").toBeLessThan(500);
    for (const from of [0, 500, 1000, 1500, 2000]) {
      expect(samples.some((s) => s.t >= from && s.t < from + 500), `a sample in ${from}-${from + 500} ms`).toBe(true);
    }

    const stops = samples.filter((s) => s.inContainer);
    expect(stops, `Tab stops inside the container (of ${samples.length} samples)`).toEqual([]);
  });

  // Production, 25 Nov: Google's script is `async`, and in 4 of 5 loads the component mounted before it arrived;
  // the old code then gave up for good. Here the script is HELD until the test releases it, after the component has
  // mounted, so the order is fixed by the test, not by how fast the dev server happens to be.
  test("late script: the button still renders, with no Tab stop while waiting", async ({ page }) => {
    await page.addInitScript(() => {
      (window as unknown as { __gsiMode: string }).__gsiMode = "rendered";
      localStorage.setItem("cookie-consent", "accepted");
    });
    await mockApiFallback(page);
    let release: () => void = () => undefined;
    const released = new Promise<void>((resolve) => { release = resolve; });
    await page.route("https://accounts.google.com/gsi/client**", async (route) => {
      await released;
      await route.fulfill({ status: 200, contentType: "application/javascript", body: STUB });
    });

    // "commit", not the default "load": the load event waits for async scripts, so it would wait on the held one.
    await page.goto("/login", { waitUntil: "commit" });
    const signIn = page.getByRole("button", { name: /^sign in$/i });
    await signIn.waitFor();
    const container = page.getByTestId("google-signin-button");

    // While the script is held back: mounted, waiting, and no stop.
    expect(await page.evaluate(() => typeof (window as unknown as { google?: unknown }).google)).toBe("undefined");
    await signIn.focus();
    await page.keyboard.press("Tab");
    expect(await container.evaluate((c) => c.contains(document.activeElement))).toBe(false);
    await expect(container).toHaveAttribute("data-status", "loading");

    // Release the script: it now certainly arrives after mount.
    release();

    // After it arrives: rendered, revealed and reachable.
    await expect(container).toHaveAttribute("data-status", "ready", { timeout: 5000 });
    await signIn.focus();
    await page.keyboard.press("Tab");
    expect(await container.evaluate((c) => c.contains(document.activeElement))).toBe(true);
  });

  test("rendered (control): once Google sizes its button, it is an ordinary Tab stop", async ({ page }) => {
    const samples = await sampleTabStops(page, "rendered");

    expect(samples.some((s) => s.inContainer), "the probe sees the button's stop").toBe(true);
    // And it is reachable within a second, not only after the 2.5 s deadline.
    const firstStop = samples.find((s) => s.inContainer);
    expect(firstStop?.t ?? Infinity).toBeLessThan(1000);
  });
});

// GOOGLE-BUTTON-INVISIBLE, 21 Dec: in real Chrome the button never appeared, because the loading state was
// `invisible`. With the "needs-visible" stub this test goes red if `invisible` comes back (checked when it was written).
test.describe("Google sign-in button: drawn by a button that only draws when shown", () => {
  // React's dev StrictMode runs the effect twice, so the stub draws two frames here (production draws one).
  const frameOf = (page: Page) => page.getByTestId("google-signin-button").locator("iframe").first();

  async function openWith(page: Page, path: string, mode: Mode): Promise<void> {
    await page.addInitScript((m: Mode) => {
      (window as unknown as { __gsiMode: Mode }).__gsiMode = m;
      localStorage.setItem("cookie-consent", "accepted");
    }, mode);
    await mockApiFallback(page);
    await page.route("https://ipapi.co/**", (route) => route.abort());
    await page.route("https://*.tile.openstreetmap.org/**", (route) => route.abort());
    await page.route("https://accounts.google.com/gsi/client**", (route) =>
      route.fulfill({ status: 200, contentType: "application/javascript", body: STUB }),
    );
    await page.goto(path);
  }

  for (const path of ["/login", "/register"]) {
    test(`${path}: the button is ready, with no failure line`, async ({ page }) => {
      await openWith(page, path, "needs-visible");
      const container = page.getByTestId("google-signin-button");

      await expect(container).toHaveAttribute("data-status", "ready", { timeout: 5000 });
      await expect(frameOf(page)).toHaveCSS("width", "300px");
      await expect(page.getByText("Google's button didn't load", { exact: false })).toHaveCount(0);
    });
  }

  // White bars (SIGNUP-FIXES flag 8): on a dark page Chrome paints an opaque light backdrop around Google's light frame,
  // because the frame's document is light and the page is `color-scheme: dark`. Since COLOR-SCHEME-NATIVE (22 Dec)
  // every page is dark when its dark set applies, not only the ink pages, so the frame is `color-scheme: light` on
  // every page. Checked on the pixels: the stub's frame is an empty light document, so with the fix the page shows
  // through it, and without it Chrome fills it with the light backdrop.
  async function frameCentre(page: Page): Promise<[number, number, number]> {
    const png = await frameOf(page).screenshot();
    return page.evaluate(async (b64) => {
      const img = new Image();
      img.src = `data:image/png;base64,${b64}`;
      await img.decode();
      const c = document.createElement("canvas");
      c.width = img.width;
      c.height = img.height;
      const ctx = c.getContext("2d")!;
      ctx.drawImage(img, 0, 0);
      const d = ctx.getImageData(Math.floor(img.width / 2), Math.floor(img.height / 2), 1, 1).data;
      return [d[0], d[1], d[2]] as [number, number, number];
    }, png.toString("base64"));
  }
  const isLight = ([r, g, b]: [number, number, number]) => (r + g + b) / 3 > 200;

  test("the frame is color-scheme light on every page, and no light backdrop is painted on a dark one", async ({ page }) => {
    // The ink page: dark in every scheme.
    await openWith(page, "/register", "needs-visible");
    await expect(frameOf(page)).toHaveCSS("width", "300px");
    await expect(frameOf(page)).toHaveCSS("color-scheme", "light");
    expect(await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme)).toBe("dark");
    expect(isLight(await frameCentre(page)), "a light backdrop in the frame on /register").toBe(false);

    // /login, ink too since ACCOUNT-PAGES (23 Dec 2026): dark on a light device as well, and the frame still light.
    await page.emulateMedia({ colorScheme: "light" });
    await page.goto("/login");
    await expect(page.getByTestId("google-signin-button")).toHaveAttribute("data-status", "ready", { timeout: 5000 });
    await expect(frameOf(page)).toHaveCSS("width", "300px");
    expect(await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme)).toBe("dark");
    await expect(frameOf(page)).toHaveCSS("color-scheme", "light");
    expect(isLight(await frameCentre(page)), "a light backdrop in the frame on a dark /login").toBe(false);

    // And on a dark device.
    await page.emulateMedia({ colorScheme: "dark" });
    expect(await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme)).toBe("dark");
    await expect(frameOf(page)).toHaveCSS("color-scheme", "light");
    expect(isLight(await frameCentre(page)), "a light backdrop in the frame on /login on a dark device").toBe(false);
  });
});
