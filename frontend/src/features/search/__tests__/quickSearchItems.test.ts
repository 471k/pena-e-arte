import { describe, it, expect } from "vitest";
import { matchPages, pagesOf, rowsOf, seeAllRow, STUDIO_ACTION_PAGES } from "../quickSearchItems";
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

  it.each(["new", "book", "walk-in", "phone", "appointment"])("'%s' finds New appointment", (typed) => {
    expect(matchPages([...pages, ...STUDIO_ACTION_PAGES], typed).map((p) => p.href)).toContain("/appointments/new");
  });

  it("shows five at most", () => {
    const many = Array.from({ length: 9 }, (_, i) => ({ label: `Report ${i}`, href: `/r/${i}` }));
    expect(matchPages(many, "report")).toHaveLength(5);
  });
});

describe("seeAllRow", () => {
  it("there is no row while the group already shows every match (five or fewer)", () => {
    expect(seeAllRow("clients", 0, { type: "list", to: "/clients" })).toBeNull();
    expect(seeAllRow("clients", 5, { type: "list", to: "/clients" })).toBeNull();
  });

  it("from six matches on, the row names the real total and what is counted", () => {
    expect(seeAllRow("clients", 6, { type: "list", to: "/clients" })).toEqual({
      key: "see-all-clients", primary: "See all 6 clients", action: { type: "list", to: "/clients" }, total: 6, noun: "clients",
    });
    expect(seeAllRow("studios", 12, { type: "list", to: "/platform/studios" })?.primary).toBe("See all 12 studios");
    expect(seeAllRow("help", 9, { type: "help-search" })?.primary).toBe("See all 9 help articles");
  });

  it("an unknown total gives no row: an API from before the count existed never shows a guessed number", () => {
    expect(seeAllRow("clients", undefined, { type: "list", to: "/clients" })).toBeNull();
  });

  it("upcoming appointments and pages have no list to open, whatever the number", () => {
    expect(seeAllRow("appointments", 40, { type: "list", to: "/schedule" })).toBeNull();
    expect(seeAllRow("pages", 40, { type: "list", to: "/" })).toBeNull();
  });
});

describe("rowsOf", () => {
  const item = { key: "client-1", primary: "Ana Kola", action: { type: "navigate" as const, to: "/clients/1" } };

  it("is the group's results, then its See all row when it has one", () => {
    const seeAll = seeAllRow("clients", 12, { type: "list", to: "/clients" });

    expect(rowsOf({ id: "clients", label: "Clients", items: [item], seeAll }).map((r) => r.key)).toEqual(["client-1", "see-all-clients"]);
    expect(rowsOf({ id: "clients", label: "Clients", items: [item], seeAll: null })).toEqual([item]);
    expect(rowsOf({ id: "pages", label: "Pages", items: [item] })).toEqual([item]);
  });
});
