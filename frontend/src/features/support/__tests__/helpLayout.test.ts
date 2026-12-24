import { readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";
import { HELP_SHEET_QUERY } from "../helpLayout";

const read = (file: string): string => readFileSync(path.resolve(__dirname, "../../../", file), "utf8").replaceAll("\r\n", "\n");

describe("the help button's place", () => {
  const css: string = read("index.css");

  it("the window's code and its styles agree on when it is a sheet", () => {
    expect(css).toContain(`@custom-variant help-sheet {\n  @media ${HELP_SHEET_QUERY} {\n    @slot;\n  }\n}`);
  });

  it("stands above the safe area, the cookie notice and a page's own bar", () => {
    const rule: string = /--help-bottom: calc\((.+)\);/.exec(css)?.[1] ?? "";
    for (const part of ["16px", "env(safe-area-inset-bottom, 0px)", "var(--cookie-bar-h, 0px)", "var(--page-bar-h, 0px)"]) {
      expect(rule).toContain(part);
    }
  });

  it.each(["AdminLayout", "ArtistLayout", "ClientLayout", "OwnerLayout"])("%s's content leaves room for it at its end", (layout) => {
    expect(read(`layouts/${layout}.tsx`)).toMatch(/pb-\[var\(--cookie-bar-h,0px\)\] help-room/);
  });

  it("every footer of a public page leaves room for it", () => {
    const footers: string[] = read("shared/components/SiteFooter.tsx").match(/<footer className="[^"]*"/g) ?? [];
    expect(footers.length).toBeGreaterThan(0);
    for (const footer of footers) expect(footer).toContain("help-room");
  });
});
