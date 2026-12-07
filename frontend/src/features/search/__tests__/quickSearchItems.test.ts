import { describe, it, expect } from "vitest";
import { matchPages, pagesOf } from "../quickSearchItems";
import { buildArtistSections } from "@/layouts/artistNavSections";
import { flattenNavItems } from "@/shared/utils/navSections";
import type { NavSection } from "@/shared/types/navItem";

// PB4: the quick search's "Pages" group is read from the role's own menu.

const SECTIONS: NavSection[] = [
  { id: "a", entries: [
    { label: "Dashboard", href: "/dashboard", icon: null },
    { label: "Schedule", href: "/schedule", icon: null },
    { id: "forms", label: "Forms", icon: null, children: [
      { label: "Intake", href: "/forms/intake", icon: null },
      { label: "Consent", href: "/forms/consent", icon: null },
    ] },
  ] },
  { id: "b", label: "Money", entries: [
    { label: "Payments", href: "/payments", icon: null },
    { label: "Schedule (again)", href: "/schedule", icon: null },
  ] },
];

describe("pagesOf", () => {
  it("lists every link once, in menu order, with the group a nested link sits in", () => {
    expect(pagesOf(SECTIONS)).toEqual([
      { label: "Dashboard", href: "/dashboard" },
      { label: "Schedule", href: "/schedule" },
      { label: "Intake", href: "/forms/intake", group: "Forms" },
      { label: "Consent", href: "/forms/consent", group: "Forms" },
      { label: "Payments", href: "/payments" },
    ]);
  });

  it("covers a real menu: every link of the artist's sidebar is a page", () => {
    const sections = buildArtistSections({
      scheduleHref: "/schedule", designsHref: "/designs", reportsHref: "/conduct-reports",
      portfolioHref: "/artists/a1", notifications: true, tourIds: true,
    });
    const hrefs = new Set(flattenNavItems(sections).map((i) => i.href));

    expect(new Set(pagesOf(sections).map((p) => p.href))).toEqual(hrefs);
  });
});

describe("matchPages", () => {
  const pages = pagesOf(SECTIONS);

  it("needs two characters", () => {
    expect(matchPages(pages, "s")).toEqual([]);
    expect(matchPages(pages, " s ")).toEqual([]);
  });

  it("matches anywhere in the name, whatever the case; names that start with the text come first", () => {
    expect(matchPages(pages, "EN").map((p) => p.label)).toEqual(["Consent", "Payments"]);
    expect(matchPages(pages, "pa").map((p) => p.label)).toEqual(["Payments"]);
    expect(matchPages(pages, "en").map((p) => p.label)).toEqual(["Consent", "Payments"]);
    expect(matchPages(pages, "co").map((p) => p.label)).toEqual(["Consent"]);
  });

  it("a group's name finds the pages inside it", () => {
    expect(matchPages(pages, "forms").map((p) => p.label)).toEqual(["Intake", "Consent"]);
  });

  it("shows five at most", () => {
    const many = Array.from({ length: 9 }, (_, i) => ({ label: `Report ${i}`, href: `/r/${i}` }));
    expect(matchPages(many, "report")).toHaveLength(5);
  });
});
