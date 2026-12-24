import { describe, it, expect } from "vitest";
import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { HELP_ARTICLES, FAQ_ITEMS } from "../helpContent";
import { HelpRole } from "../help.types";
import { searchHelp } from "../helpSearch";

// OWNER-DASHBOARD 3.6: the Theme switch is described for every signed-in role, in Help and in the manual.
const article = HELP_ARTICLES.find((a) => a.id === "choose-light-or-dark");
const text = article ? [article.summary, ...article.steps, ...(article.tips ?? [])].join(" ") : "";

describe("Help: Choose light or dark (3.6)", () => {
  it("is there for every signed-in role", () => {
    expect(article?.roles).toEqual(expect.arrayContaining([HelpRole.Client, HelpRole.Artist, HelpRole.Owner, HelpRole.Admin]));
  });

  it("says where, the three choices, this browser only, Device follows the device, and the always-dark pages", () => {
    expect(text).toMatch(/account menu/);
    expect(text).toMatch(/Device, Light or Dark/);
    expect(text).toMatch(/this device and in this browser only/);
    expect(text).toMatch(/follows your phone or computer/);
    expect(text).toMatch(/Home, Discover and the studio sign-up page/);
  });

  it("is found by the words people use", () => {
    expect(article?.keywords).toEqual(expect.arrayContaining(["dark mode", "light mode", "theme", "appearance", "night"]));
    for (const q of ["dark mode", "appearance", "night"]) {
      const hits = searchHelp(q, HELP_ARTICLES, FAQ_ITEMS).filter((r) => r.type === "article").map((r) => r.id);
      expect(hits).toContain("choose-light-or-dark");
    }
  });

  it("the manual describes it too", () => {
    const manual = readFileSync(resolve(__dirname, "../../../../public/user-manual/index.html"), "utf8");
    const section = /<section id="choose-light-or-dark"[\s\S]*?<\/section>/.exec(manual)?.[0] ?? "";
    // The article about the menu, which describes the account menu, leads to it.
    expect(/<section id="navigation-sidebar"[\s\S]*?<\/section>/.exec(manual)?.[0]).toMatch(/Theme[\s\S]*<a href="#choose-light-or-dark">/);
    expect(section).toMatch(/Theme/);
    expect(section).toMatch(/Device/);
    expect(section).toMatch(/this device and in this browser only/);
  });
});
