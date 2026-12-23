import { describe, it, expect } from "vitest";
import { safeRedirect } from "@/shared/utils/safeRedirect";

describe("safeRedirect (ACCOUNT-PAGES)", () => {
  it.each([
    ["/book", "/book"],
    ["/my-appointments/42?tab=notes#payments", "/my-appointments/42?tab=notes#payments"],
    ["/s/ink?from=a%20b", "/s/ink?from=a%20b"],
    ["/book/../login", "/login"],
  ])("keeps a path of this site: %s", (raw, path) => {
    expect(safeRedirect(raw)).toBe(path);
  });

  it.each([
    [null], [""], ["book"], ["//evil.example"], ["/\\evil.example"], ["/\t/evil.example"], ["/\n/evil.example"],
    ["https://evil.example/book"], ["javascript:alert(1)"], ["//"],
  ])("drops anything a browser would take to another site, or that isn't a path: %j", (raw) => {
    expect(safeRedirect(raw)).toBe("");
  });
});
