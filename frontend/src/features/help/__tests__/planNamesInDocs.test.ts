import { describe, it, expect } from "vitest";
import { HELP_ARTICLES, FAQ_ITEMS } from "../helpContent";
// `?raw` (declared by vite/client) returns the file's raw text content — avoids needing
// Node's `fs`/`path` (not in this project's browser-scoped tsconfig.app.json `types`)
// just to read a static file for a plain unit test. See src/shared/__tests__/manifest.test.ts
// for the same pattern.
import userManualHtml from "../../../../public/user-manual/index.html?raw";

// Drift guard (D1/D7) — these strings all describe a retired catalogue: the five-tier one
// (Pro/"Professional"), the old hand-typed "save 17%" yearly-discount copy, and (W2, 2026-12-05)
// the pre-W2 names Starter/Growth/Premium with their EUR prices. Any hit here means Help or
// the manual fell out of sync with the current catalogue (Free, Solo, Studio, Studio Plus) and
// its computed yearly saving (see architecture.md Decisions Log, "W2 plan catalogue").
// "€49/mo" and "€490/yr" are no longer banned: since W2 they are Studio's real EUR prices.
// "Growth" alone is allowed: it is also an owner menu section.
const STALE_PATTERNS: RegExp[] = [
  /\bProfessional\b/,
  /Save 17%/,
  /\bPro plan\b/,
  /\bStarter\b/,
  /\bPremium\b/,
  /\bGrowth (plan|and)\b/,
  /€(29|59|79)\/mo/,
  /€(290|590|790)\/yr/,
];

const helpContentText = JSON.stringify(HELP_ARTICLES) + JSON.stringify(FAQ_ITEMS);

describe("plan names stay in sync across docs", () => {
  it.each(STALE_PATTERNS)("helpContent.ts has no match for %s", (pattern) => {
    expect(helpContentText).not.toMatch(pattern);
  });

  it.each(STALE_PATTERNS)("the standalone user manual has no match for %s", (pattern) => {
    expect(userManualHtml).not.toMatch(pattern);
  });
});
