import { describe, it, expect } from "vitest";

// Every source file as text (no test files). Vite resolves the glob at transform time, so this needs no Node API.
const sources: Record<string, string> = import.meta.glob<string>(
  ["/src/**/*.{ts,tsx}", "!/src/**/__tests__/**", "!/src/**/*.test.{ts,tsx}", "!/src/test/**"],
  { query: "?raw", import: "default", eager: true },
);

/**
 * The brand colour reaches the screen through tokens (`primary`, `primary-hover`, `primary-foreground`, `link`,
 * `ring`, `accent`), which each theme scope sets and whose contrast was measured there (index.css). A raw
 * `violet-600` ignores the scope: it is the wrong violet in After Hours, and nobody measured it.
 * The public pages were cleaned on 6 Dec 2026 (#558), the rest of the app on 7 Dec 2026.
 */
describe("raw violet classes", () => {
  it("the scan really reads the app's source", () => {
    expect(Object.keys(sources).length).toBeGreaterThan(300);
    expect(Object.keys(sources)).toContain("/src/features/auth/components/LoginPage.tsx");
  });

  it("no component uses a raw Tailwind violet class", () => {
    const offenders: string[] = [];
    for (const [path, text] of Object.entries(sources)) {
      text.split("\n").forEach((line, index) => {
        if (/\bviolet-\d{2,3}\b/.test(line)) offenders.push(`${path}:${index + 1}: ${line.trim().slice(0, 100)}`);
      });
    }

    expect(offenders).toEqual([]);
  });
});
