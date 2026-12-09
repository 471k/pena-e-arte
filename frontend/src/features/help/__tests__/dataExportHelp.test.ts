import { describe, it, expect } from "vitest";
import { HELP_ARTICLES, FAQ_ITEMS } from "../helpContent";
// `?raw` (declared by vite/client): the served manual's text, as planNamesInDocs.test.ts reads it.
import userManualHtml from "../../../../public/user-manual/index.html?raw";

// D29 step 1 (8 Dec 2026): the pricing page may say "Export your clients, appointments and payments" and links to the
// manual's "Take your data with you" section. In-app Help and the manual must both carry it, name the same three
// exports, and say what is not exported, so the public line never promises more than Help can show.

const ARTICLE_ID = "owner-data-export";

function manualSection(id: string): string {
  const start = userManualHtml.indexOf(`<section id="${id}"`);
  expect(start, `manual section #${id}`).toBeGreaterThan(-1);
  return userManualHtml.slice(start, userManualHtml.indexOf("</section>", start));
}

describe("Help: Take your data with you (D29 step 1)", () => {
  const article = HELP_ARTICLES.find((a) => a.id === ARTICLE_ID);
  const faq = FAQ_ITEMS.find((f) => f.question === "Can I leave and keep my data?");

  it("in-app Help has the owner article, with the three exports and where each button is", () => {
    expect(article).toBeDefined();
    expect(article!.title).toBe("Take your data with you");
    expect(article!.roles).toEqual(["owner"]);
    const steps = article!.steps.join(" ");
    for (const place of ["go to Clients", "go to Schedule", "go to Payments", "go to Reports"]) expect(steps).toContain(place);
    expect(steps.match(/Export CSV/g)).toHaveLength(4);
  });

  it("in-app Help says what is not exported yet", () => {
    const warnings = (article!.warnings ?? []).join(" ");
    for (const missing of ["medical notes", "consent forms", "intake answers", "portfolio images", "messages", "session split"]) {
      expect(warnings).toContain(missing);
    }
  });

  it("the billing article and the FAQ lead to it", () => {
    expect(HELP_ARTICLES.find((a) => a.id === "owner-billing")!.relatedArticleIds).toContain(ARTICLE_ID);
    expect(faq).toBeDefined();
    expect(faq!.roles).toEqual(["owner"]);
    expect(faq!.relatedArticleIds).toContain(ARTICLE_ID);
  });

  it("the manual has the same section, registered in its navigation, with the same steps and limits", () => {
    expect(userManualHtml).toContain(`<a href="#${ARTICLE_ID}" data-nav-link>Take your data with you</a>`);
    const section = manualSection(ARTICLE_ID);
    expect(section).toContain("Take your data with you</h2>");
    expect(section.match(/<span class="step-title">Export CSV<\/span>/g)).toHaveLength(4);
    for (const missing of ["medical notes", "consent forms", "intake answers", "portfolio images", "messages", "session split"]) {
      expect(section).toContain(missing);
    }
  });

  it("every in-manual link of the new section points at a section that exists", () => {
    const targets = Array.from(manualSection(ARTICLE_ID).matchAll(/href="#([a-z0-9-]+)"/g)).map((m) => m[1]);
    expect(targets.length).toBeGreaterThan(0);
    for (const id of targets) expect(userManualHtml, `#${id}`).toContain(`<section id="${id}"`);
  });

  it("the manual's billing section, pricing section and FAQ point at it", () => {
    expect(manualSection("owner-billing")).toContain(`href="#${ARTICLE_ID}"`);
    expect(manualSection("guest-pricing")).toContain(`href="#${ARTICLE_ID}"`);
    const manualFaq = manualSection("ref-faq");
    expect(manualFaq).toContain("Can I leave and keep my data?");
    expect(manualFaq).toContain(`href="#${ARTICLE_ID}"`);
  });

  it("neither surface calls the three exports 'all your data' or uses an em dash in the new text", () => {
    const helpText = [article!.summary, ...article!.steps, ...(article!.tips ?? []), ...(article!.warnings ?? []), faq!.answer].join(" ");
    for (const text of [helpText, manualSection(ARTICLE_ID)]) {
      expect(text).not.toMatch(/all (of )?your data|everything/i);
      expect(text).not.toContain("—");
    }
  });
});
