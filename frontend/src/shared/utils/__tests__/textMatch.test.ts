import { describe, it, expect } from "vitest";
import { fold, splitMatches } from "../textMatch";

const marked = (text: string, term: string) => splitMatches(text, term).map((p) => (p.match ? `[${p.text}]` : p.text)).join("");

describe("textMatch", () => {
  it("ignores case, accents and the spaces around a term", () => {
    expect(fold("  Koçi ËNDËRR ")).toBe("koci enderr");
  });

  it.each([
    ["Mr Koçi and koci", "KOCI", "Mr [Koçi] and [koci]"],
    ["Mr Koc\u0327i", "koçi", "Mr [Koc\u0327i]"],
    ["😀 ëndërr", "ender", "😀 [ëndër]r"],
    ["nothing here", "koci", "nothing here"],
    ["ends with rose", "rose", "ends with [rose]"],
    ["anything", "  ", "anything"],
    ["a.b (c)", ".b (", "a[.b (]c)"],
  ])("marks what matches in %s for %s", (text, term, expected) => {
    expect(marked(text, term)).toBe(expected);
    expect(splitMatches(text, term).map((p) => p.text).join("")).toBe(text);
  });
});
