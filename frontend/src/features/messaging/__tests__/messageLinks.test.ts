import { describe, it, expect } from "vitest";
import { splitLinks } from "../messageLinks";

const links = (text: string) => splitLinks(text).filter((p) => p.href !== undefined).map((p) => p.href);

describe("splitLinks", () => {
  it.each([
    ["See https://tattooos.co/pricing", ["https://tattooos.co/pricing"]],
    ["HTTP://Example.com works too", ["HTTP://Example.com"]],
    ["one https://a.co two http://b.co/x?y=1&z=2#t three", ["https://a.co", "http://b.co/x?y=1&z=2#t"]],
  ])("finds the addresses in %j", (text, expected) => {
    expect(links(text)).toEqual(expected);
  });

  it.each([
    ["Look at https://a.co/b.", "https://a.co/b"],
    ["Really, https://a.co/b?!", "https://a.co/b"],
    ["(it's https://a.co/b)", "https://a.co/b"],
    ["(https://en.wikipedia.org/wiki/Tattoo_(disambiguation)).", "https://en.wikipedia.org/wiki/Tattoo_(disambiguation)"],
    ["“https://a.co/b”, she said", "https://a.co/b"],
    ["https://a.co/b/", "https://a.co/b/"],
  ])("leaves the sentence's punctuation out of %j", (text, address) => {
    expect(links(text)).toEqual([address]);
  });

  it.each([
    "javascript:alert(1)", "data:text/html,<b>hi</b>", "ftp://a.co/b", "tattooos.co", "ana@example.com", "https://", "http://?",
  ])("leaves %j as text", (text) => {
    expect(splitLinks(text)).toEqual([{ text }]);
  });

  it("never changes a character of the message", () => {
    const text = "Hi (https://a.co/b). javascript:x https://… \n https://c.co/ë?q=“z”, bye";
    expect(splitLinks(text).map((p) => p.text).join("")).toBe(text);
    expect(splitLinks("")).toEqual([]);
  });

  it("handles 2,000 brackets without delay", () => {
    expect(links(`https://a.co/${")".repeat(1987)}`)).toEqual(["https://a.co/"]);
  });
});
