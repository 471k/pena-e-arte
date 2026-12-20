import { describe, expect, it } from "vitest";
import { emptyStudiosHeading, emptyWorkHeading, studiosCount, worksCount, type EmptyWork } from "../discoverCopy";

const NOTHING: EmptyWork = { style: "", category: "", words: "", city: "Tirana", radius: 50 };

describe("Discover's empty headings name the search (DISCOVER-FIXES 5.9)", () => {
  it.each<[Partial<EmptyWork>, string]>([
    [{}, "No work in Tirana yet"],
    [{ style: "Watercolor" }, "No Watercolor work in Tirana yet"],
    [{ style: "Watercolor", radius: "anywhere" }, "No Watercolor work yet"],
    [{ radius: "anywhere" }, "No work yet"],
    [{ city: "" }, "No work near you yet"],
    [{ category: "healed", style: "Fineline" }, "No healed Fineline work in Tirana yet"],
    [{ category: "design" }, "No flash or designs in Tirana yet"],
    [{ words: "koi", radius: "anywhere" }, "No work matching “koi” yet"],
  ])("%o", (part, heading) => {
    expect(emptyWorkHeading({ ...NOTHING, ...part })).toBe(heading);
  });

  it("studios", () => {
    expect(emptyStudiosHeading("Tirana", 10)).toBe("No studios in Tirana yet");
    expect(emptyStudiosHeading("", 10)).toBe("No studios near you yet");
    expect(emptyStudiosHeading("Tirana", "anywhere")).toBe("No studios yet");
  });
});

describe("the counts", () => {
  it("one is singular, and no total is no number", () => {
    expect(worksCount(1, "in Tirana")).toBe("1 work in Tirana");
    expect(worksCount(0, "everywhere")).toBe("0 works everywhere");
    expect(worksCount(NaN, "in Tirana")).toBe("Tattoo work in Tirana");
    expect(studiosCount(1, "near you")).toBe("1 studio near you");
    expect(studiosCount(39, "near you")).toBe("39 studios near you");
    expect(studiosCount(40, "near you")).toBe("40+ studios near you");
  });
});
