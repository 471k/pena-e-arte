import { describe, expect, it } from "vitest";
import { hasPublicHelp } from "../visitorPages";

describe("where the public help button is", () => {
  it.each([
    "/", "/features", "/pricing", "/use/solo-artists", "/faq", "/contact", "/map", "/discover", "/s/a-studio", "/artist/an-artist", "/book",
  ])("on %s, for a visitor", (path) => {
    expect(hasPublicHelp(path, false)).toBe(true);
  });

  it.each([
    "/embed/a-studio", "/share/token", "/unsubscribe", "/login", "/register", "/register-studio", "/forgot-password", "/reset-password",
    "/confirm-email", "/pay/1", "/s/a-studio/more", "/terms", "/dashboard",
  ])("not on %s", (path) => {
    expect(hasPublicHelp(path, false)).toBe(false);
    expect(hasPublicHelp(path, true)).toBe(false);
  });

  it("a signed-in person has it on these pages too, except where the signed-in header brings its own", () => {
    expect(hasPublicHelp("/discover", true)).toBe(true);
    expect(hasPublicHelp("/", true)).toBe(false);
    expect(hasPublicHelp("/book", true)).toBe(false);
  });
});
