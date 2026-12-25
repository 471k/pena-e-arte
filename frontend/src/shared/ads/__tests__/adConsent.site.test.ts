// @vitest-environment-options { "url": "https://app.tattooos.co/" }
import { afterEach, expect, it, vi } from "vitest";
import { adChoice, saveAdChoice } from "../adConsent";
import { removeMetaCookies } from "../metaPixel";

// META-PIXEL M5: on our own addresses, in jsdom's real cookie jar.
afterEach(() => { vi.restoreAllMocks(); });

it("runs on app.tattooos.co", () => {
  expect(window.location.hostname).toBe("app.tattooos.co");
});

it("the answer covers the whole domain, and only over https", () => {
  const written = vi.spyOn(document, "cookie", "set");
  saveAdChoice("allow");
  expect(written).toHaveBeenCalledExactlyOnceWith(
    "tattooos_ad_cookies=allow; Path=/; Max-Age=15552000; SameSite=Lax; Secure; Domain=tattooos.co");
  expect(adChoice()).toBe("allow");
});

it("removes Meta's cookies whichever domain they were set for", () => {
  document.cookie = "_fbp=a; Path=/; Domain=tattooos.co";
  document.cookie = "_fbp=b; Path=/";
  document.cookie = "_fbc=c; Path=/; Domain=app.tattooos.co";
  document.cookie = "_fbleid=d; expires=Fri, 01 Jan 2100 00:00:00 GMT;domain=.tattooos.co;SameSite=Lax;path=/"; // as Meta writes it
  document.cookie = "kept=1; Path=/";
  expect(document.cookie).toContain("_fbp=a");

  removeMetaCookies();

  expect(document.cookie).not.toMatch(/_fb/);
  expect(document.cookie).toContain("kept=1");
});
