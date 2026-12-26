import { describe, expect, it } from "vitest";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { PRIVACY_LAST_UPDATED } from "@/features/public/legal/legalMeta";

// META-PIXEL §5.6. Meta's pixel is switched on by one line in cd.yml, in the production image only, and never before the
// Privacy Policy has its new date. The date may come first (SUPPORT-REQUEST-POLICY, 25 Dec 2026): it also publishes the lines
// about support requests, which can't wait for the pixel.
const root = resolve(__dirname, "../../..");
const read = (file: string): string => readFileSync(resolve(root, file), "utf8");

/** The line that a build gets. A comment that mentions the name isn't one. */
const SETS_IT = /^\s*VITE_META_PIXEL_ID=(.*)$/gm;

describe("the switch for Meta's pixel", () => {
  const cd = read(".github/workflows/cd.yml");
  const lines = [...cd.matchAll(SETS_IT)];

  it("is not on before the Privacy Policy has its new date", () => {
    expect(lines.length).toBeLessThanOrEqual(PRIVACY_LAST_UPDATED === null ? 0 : 1);
  });

  it("is only ever in the production image's build arguments", () => {
    const publicUrls = [...cd.matchAll(/^\s*VITE_PUBLIC_URL=(\S+)$/gm)];
    expect(publicUrls.map(([, url]) => url)).toEqual(["https://app.tattooos.co", "https://staging.tattooos.co"]);
    for (const line of lines) {
      const buildOfLine = cd.slice(cd.lastIndexOf("build-args: |", line.index), cd.indexOf("APP_COMMIT_SHA=", line.index));
      expect(buildOfLine).toContain("VITE_PUBLIC_URL=https://app.tattooos.co");
      expect(line[1]).toMatch(/^\d{10,20}$/);
    }
  });

  it("is off everywhere else: the CI build, the image's default, the examples", () => {
    expect(read(".github/workflows/ci.yml")).not.toMatch(/VITE_META_PIXEL_ID/);
    expect(read("frontend/Dockerfile")).toMatch(/^ARG VITE_META_PIXEL_ID=""$/m);
    for (const example of [".env.example", "frontend/.env.example"]) expect(read(example)).toMatch(/^VITE_META_PIXEL_ID=\r?$/m);
  });
});
