import { describe, it, expect } from "vitest";
import { changedFacts } from "../kb/fact-check.ts";
import { parseInline, type KbEntry } from "../kb/kb.ts";

const inline = (source: string) => parseInline(source).parts;
const article = (summary: string, steps: string[], change: Partial<KbEntry> = {}): KbEntry => ({
  id: "move-it", type: "article", title: "Move it", topic: "Designs", audiences: ["client"], route: "/book", keywords: ["move"],
  manualIds: [], status: "published", suggested: false, targets: [],
  summary: inline(summary), steps: steps.map(inline), answer: [], ...change,
});
const OLD = article(
  "You can move an appointment up to 24 hours before it starts.",
  ['Open **My bookings** and click "Reschedule".', "Read [the rules](/rules). A deposit is not refunded."],
);
const steps = ['Open **My bookings** and click "Reschedule".', "Read [the rules](/rules). A deposit is not refunded."];

describe("changedFacts", () => {
  it("lets the tone change", () => {
    expect(changedFacts(OLD, article(
      "Need another time? You can move it up to 24 hours before it starts.",
      ['Head to **My bookings** and hit "Reschedule".', "Have a look at [the rules](/rules). A deposit is not refunded."],
    ))).toEqual([]);
  });

  it.each([
    ["a number", "You can move an appointment up to 48 hours before it starts.", 'number "24"'],
    ["a condition that got weaker", "You move an appointment up to 24 hours before it starts.", 'condition "can"'],
    ["a condition that was turned round", "You can't move an appointment up to 24 hours before it starts.", 'condition "not"'],
    ["a new condition", "You can only move an appointment up to 24 hours before it starts.", 'condition "only"'],
  ])("finds %s", (_, summary, problem) => {
    expect(changedFacts(OLD, article(summary, steps)).join("\n")).toContain(problem);
  });

  it.each([
    ["a label", ['Open **My bookings** and click "Move".', steps[1]!], 'label "Reschedule"'],
    ["bold text", ['Open **Bookings** and click "Reschedule".', steps[1]!], 'bold "My bookings"'],
    ["a link", [steps[0]!, "Read [the rules](/policy). A deposit is not refunded."], 'link "/rules"'],
    ["a sentence about money", [steps[0]!, "Read [the rules](/rules). You do not get a deposit back."], "this sentence never changes: A deposit is not refunded."],
    ["a missing step", [steps[0]!], "Steps: 2 item(s), now 1"],
    ["steps in another order", [steps[1]!, steps[0]!], "Steps 1: label"],
  ])("finds %s", (_, changed, problem) => {
    expect(changedFacts(OLD, article("You can move an appointment up to 24 hours before it starts.", changed)).join("\n")).toContain(problem);
  });

  it.each([
    ["title", { title: "Move something" }], ["route", { route: "/other" }], ["keywords", { keywords: [] }], ["audiences", { audiences: ["owner"] }],
  ] satisfies [string, Partial<KbEntry>][])("finds a changed %s", (key, change) => {
    expect(changedFacts(OLD, { ...OLD, ...change })).toEqual([`"${key}" changed`]);
  });

  it("lets an article become a suggested one", () => {
    expect(changedFacts(OLD, { ...OLD, suggested: true })).toEqual([]);
  });

  it("never lets the legal documents article change", () => {
    const legal = { ...OLD, id: "legal-documents" };
    expect(changedFacts(legal, { ...legal, summary: inline("Move an appointment? You can, up to 24 hours before it starts.") }))
      .toContain("this article never changes");
  });
});
