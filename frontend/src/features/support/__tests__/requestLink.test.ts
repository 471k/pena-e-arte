import { describe, expect, it } from "vitest";
import { asksForRequest, REQUEST_SEARCH, withoutRequest } from "../requestLink";

describe("the address of a support request", () => {
  it("is recognised, and only it", () => {
    expect(asksForRequest(REQUEST_SEARCH)).toBe(true);
    expect(asksForRequest("?tab=1&chat=request")).toBe(true);
    expect(asksForRequest("?chat=other")).toBe(false);
    expect(asksForRequest("")).toBe(false);
  });

  it("goes from the address without taking anything else with it", () => {
    expect(withoutRequest("?tab=1&chat=request&q=a%20b")).toBe("tab=1&q=a+b");
    expect(withoutRequest(REQUEST_SEARCH)).toBe("");
  });
});
