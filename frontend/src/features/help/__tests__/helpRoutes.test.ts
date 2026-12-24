import { describe, it, expect } from "vitest";
import { matchRoutes } from "react-router-dom";
import { routes } from "@/app/router";
import { isSettingsGroupId } from "@/features/studios/settingsGroups";
import { HELP_ARTICLES } from "../helpContent";

// "Go to page" in Help, and later the assistant's links, open an article's route: it must lead to a real page. The text
// comes from support-kb/, where nothing else would notice a mistyped address.
const WITH_ROUTE = HELP_ARTICLES.flatMap((a) => (a.route ? [{ id: a.id, route: a.route }] : []));

/** The page a route opens, or null when only the catch-all "Page not found" takes it. */
function pagePattern(route: string): string | null {
  const matches = matchRoutes(routes, route.split("?")[0]!);
  const last = matches?.at(-1)?.route.path;
  return !matches || last === "*" ? null : (last ?? "/");
}

describe("every article's route", () => {
  it.each(WITH_ROUTE)("$id opens a real page: $route", ({ route }) => {
    expect(pagePattern(route)).not.toBeNull();
  });

  it("the check can fail: an address that doesn't exist is only the catch-all's", () => {
    expect(pagePattern("/no-such-page")).toBeNull();
    expect(pagePattern("/studios/me?section=money")).not.toBeNull();
  });

  it("a Studio Settings route names a group that exists", () => {
    const sections = WITH_ROUTE.filter((a) => a.route.startsWith("/studios/me?"))
      .map((a) => ({ id: a.id, section: new URLSearchParams(a.route.split("?")[1]).get("section") }));
    expect(sections.length).toBeGreaterThan(0);
    for (const { id, section } of sections) expect(isSettingsGroupId(section), `${id}: ${section}`).toBe(true);
  });
});
