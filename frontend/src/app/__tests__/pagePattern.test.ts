import { describe, expect, it } from "vitest";
import { pagePattern } from "../pagePattern";

// What may leave the browser about the open page (SUPPORT-ASSISTANT D14): the router's own words, never what stands in the
// address bar.
describe("pagePattern", () => {
  it.each([
    ["/clients/7f3a1c52-0000-4000-8000-000000000001", "/clients/:id"],
    ["/s/a-studio", "/s/:slug"],
    ["/pay/7f3a1c52-0000-4000-8000-000000000001", "/pay/:paymentId"],
    ["/share/a-secret-token", "/share/:token"],
    ["/studios/me?section=money", "/studios/me"],
    ["/pricing", "/pricing"],
    ["/", "/"],
  ])("%s is %s", (address, pattern) => {
    expect(pagePattern(address)).toBe(pattern);
  });

  it("no pattern carries an id, a token or a search", () => {
    const secret = "7f3a1c52-0000-4000-8000-000000000001";
    for (const address of [`/clients/${secret}`, `/schedule/${secret}`, `/my-appointments/${secret}`, `/share/${secret}`, `/clients?search=${secret}`]) {
      expect(pagePattern(address) ?? "").not.toContain(secret);
    }
  });

  it.each(["/no-such-page", "//evil.example", "https://evil.example/clients", "javascript:alert(1)", "clients", ""])(
    "%s is no page of the app", (address) => {
      expect(pagePattern(address)).toBeNull();
    });
});
