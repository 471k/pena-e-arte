import { describe, it, expect } from "vitest";
import { cpSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { formatEntry, KB_ROOT, loadKb, parseEntry, parseInline, plain, type KbEntry } from "../kb/kb.ts";
import { containsPhrase, neverSay, readConfigs, suggestedProblems, validateAll, validateConfigs, type Configs } from "../kb/validate.ts";
import { helpContentFile, staleFiles } from "../kb/export-manual.ts";

const text = (value: string) => [{ kind: "text" as const, text: value }];
const ARTICLE: KbEntry = {
  id: "book-it", type: "article", title: 'Book "it"', topic: "Designs", audiences: ["client"], route: "/book", keywords: ["book"],
  related: ["other"], manualIds: [], status: "published", suggested: false, targets: [],
  summary: text("Short."), steps: [text("First."), text("Second.")], tips: [text("A tip.")], answer: [],
};
const FAQ: KbEntry = {
  id: "faq-why", type: "faq", title: "Why?", audiences: ["client", "owner"], keywords: [], manualIds: [], status: "published",
  suggested: false, targets: [], summary: [], steps: [], answer: text("Because."),
};
const messages = (source: string): string[] => parseEntry("en/x.md", source).problems.map((p) => p.message);

describe("support-kb as it is", () => {
  it("has no problem, and the committed Help files are what it gives", () => {
    expect(validateAll()).toEqual([]);
    expect(staleFiles()).toEqual([]);
  });

  it("holds every article and FAQ once, in the order people see them", () => {
    const { entries, order } = loadKb();
    expect(entries.map((e) => e.id)).toEqual([...order.articles, ...order.faqs]);
    expect(order.articles.length).toBeGreaterThanOrEqual(140);
    expect(order.faqs.length).toBeGreaterThanOrEqual(32);
  });
});

describe("an entry's file", () => {
  it("reads back exactly what was written", () => {
    for (const entry of [ARTICLE, FAQ, { ...ARTICLE, warnings: [text("Careful.")], suggested: true, targets: ["pay"], manualIds: ["old-id"] }]) {
      const { entry: back, problems } = parseEntry("en/x.md", formatEntry(entry));
      expect(problems).toEqual([]);
      expect(back).toEqual(entry);
    }
  });

  it.each([
    "Message [client name]", "<studio> & co", "2 * 3 * 4", "**not bold**", "a \\ b", "`code`", "# not a heading", "1. not a list",
    "- not a list", "PLAN_NO_API_ACCESS", "_quiet_", "&lt; stays", "Fish &amp; chips", "[a](javascript:alert(1))", "“quotes” and it's — ë ç",
  ])("keeps the text %s as text", (value) => {
    const { entry, problems } = parseEntry("en/x.md", formatEntry({ ...ARTICLE, summary: text(value), steps: [text(value)] }));
    expect(problems).toEqual([]);
    expect(entry?.summary).toEqual(text(value));
    expect(plain(entry!.steps[0]!)).toBe(value);
  });

  it("knows bold and links, and shows their words only in the in-app text", () => {
    const { parts, errors } = parseInline("Open **Billing** or [the prices](/pricing).");
    expect(errors).toEqual([]);
    expect(parts).toEqual([
      { kind: "text", text: "Open " }, { kind: "bold", text: "Billing" }, { kind: "text", text: " or " },
      { kind: "link", text: "the prices", href: "/pricing" }, { kind: "text", text: "." },
    ]);
    expect(helpContentFile([{ ...ARTICLE, summary: parts }])).toContain('summary: "Open Billing or the prices."');
  });

  it.each([
    ["raw HTML", "Go <b>now</b>", /would read as markup/],
    ["a javascript link", "[x](javascript:alert(1))", /only a page of the app/],
    ["a link to another site's address without a scheme", "[x](//evil.test)", /only a page of the app/],
    ["a plain http link", "[x](http://a.test)", /only a page of the app/],
    ["a lone bracket", "see [this", /doesn't start a link/],
    ["a lone star", "2 * 3", /would read as markup/],
    ["an open bold", "**never closed", /without its other/],
    ["an HTML code", "a&#60;b", /HTML code/],
  ])("refuses %s", (_name, line, message) => {
    const source = formatEntry(ARTICLE).replace("Short.", line);
    expect(messages(source).join()).toMatch(message);
  });

  it.each([
    ["an unknown audience", 'audiences: ["client"]', 'audiences: ["issuer"]', 'unknown audience "issuer"'],
    ["no audience", 'audiences: ["client"]', "audiences: []", "at least one audience"],
    ["an unknown key", "status: published", "status: published\nauthor: me", 'unknown key "author"'],
    ["a missing key", 'title: "Book \\"it\\""\n', "", 'missing key "title"'],
    ["a key twice", "status: published", "status: published\nstatus: draft", 'key "status" stands twice'],
    ["an unknown status", "status: published", "status: live", 'status "live" isn\'t published or draft'],
    ["text without quotes", "status: published", "route: Not Quoted", 'the value of "route" isn\'t valid: put text in "quotes"'],
    ["a route to another site", '"/book"', '"https://a.test"', 'route "https://a.test" isn\'t a page of the app'],
    ["an unknown topic", '"Designs"', '"Sketches"', 'unknown topic "Sketches"'],
    ["an article without a topic", 'topic: "Designs"\n', "", 'missing key "topic"'],
    ["an old address that isn't one", "status: published", 'manualIds: ["Not This"]\nstatus: published', 'manualIds: "Not This" isn\'t an address in the manual'],
    ["an unknown section", "## Tips", "## Hints", 'unknown section "Hints"'],
    ["a missing section", "## Summary\n\nShort.\n\n", "", 'missing section "Summary"'],
    ["a wrong number", "2. Second.", "3. Second.", '"Steps", line 2 must start with "2. "'],
    ["a second paragraph in the summary", "Short.", "Short.\n\nMore.", '"Summary" is one paragraph on one line'],
  ])("refuses %s", (_name, from, to, message) => {
    const source = formatEntry(ARTICLE);
    expect(source).toContain(from);
    expect(messages(source.replace(from, to))).toContain(message);
  });

  it("leaves drafts out of the app", () => {
    const file = helpContentFile([ARTICLE, { ...FAQ, status: "draft" }]);
    expect(file).toContain('id: "book-it"');
    expect(file).not.toContain("faq-why");
  });
});

describe("the whole folder", () => {
  function changed(change: (folder: string) => void): string[] {
    const folder = mkdtempSync(join(tmpdir(), "kb-"));
    try {
      cpSync(KB_ROOT, folder, { recursive: true });
      change(folder);
      return validateAll(folder).map((p) => `${p.file}: ${p.message}`);
    } finally {
      rmSync(folder, { recursive: true, force: true });
    }
  }
  const edit = (folder: string, file: string, from: string | RegExp, to: string): void => {
    const path = join(folder, file);
    const before = readFileSync(path, "utf8");
    const after = before.replace(from, to);
    expect(after).not.toBe(before);
    writeFileSync(path, after);
  };

  it("finds a file whose name isn't its id, and one without a place in the order", () => {
    const found = changed((folder) => writeFileSync(join(folder, "en", "new-one.md"), formatEntry(ARTICLE)));
    expect(found).toContain('en/new-one.md: the id "book-it" isn\'t the file\'s name');
    expect(found).toContain("en/book-it.md: isn't in config/order.json, which says where it stands");
  });

  it("finds two files with one id", () => {
    const found = changed((folder) => cpSync(join(folder, "en", "client-reschedule-booking.md"), join(folder, "en", "zz.md")));
    expect(found).toContain('en/zz.md: id "client-reschedule-booking" is used twice');
  });

  it("finds a related article that doesn't exist", () => {
    const found = changed((folder) => edit(folder, "en/client-reschedule-booking.md", /^status:/m, 'related: ["gone"]\nstatus:'));
    expect(found).toContain('en/client-reschedule-booking.md: related article "gone" doesn\'t exist');
  });

  it("finds a place to point at that no page has", () => {
    const found = changed((folder) => edit(folder, "en/client-reschedule-booking.md", /^status: published$/m, 'status: published\ntargets: ["no-such-place"]'));
    expect(found).toContain('en/client-reschedule-booking.md: no element has data-support-target="no-such-place"');
  });

  it("finds a missing config file", () => {
    expect(changed((folder) => rmSync(join(folder, "config", "synonyms.json"))).join()).toMatch(/config\/: .*synonyms\.json/);
  });
});

describe("suggested articles", () => {
  const some = (count: number, change: Partial<KbEntry> = {}): KbEntry[] =>
    Array.from({ length: count }, (_, i) => ({ ...ARTICLE, id: `a-${i}`, audiences: ["guest", "client", "artist", "owner", "admin"], suggested: true, ...change }));

  it.each([[5, 5], [6, 0], [10, 0], [11, 5]])("%i for each audience give %i problems", (count, problems) => {
    expect(suggestedProblems(some(count))).toHaveLength(problems);
  });

  it("counts only published ones", () => {
    expect(suggestedProblems([...some(5), ...some(1, { status: "draft" })])).toHaveLength(5);
  });
});

describe("the config files", () => {
  const good = readConfigs();
  const found = (change: Partial<Configs>): string[] => validateConfigs({ ...good, ...change }).map((p) => `${p.file}: ${p.message}`);

  it("reads the phrases a reply never says from voice.md", () => {
    expect(neverSay(good.voice)).toEqual(expect.arrayContaining(["rest assured", "kindly", "Great question", "as an AI language model"]));
    expect(neverSay("# Voice\n\n## Do\n- \"yes\"\n")).toEqual([]);
  });

  it("matches whole words, whatever the case and the apostrophe", () => {
    expect(containsPhrase("Rest Assured, it works.", "rest assured")).toBe(true);
    expect(containsPhrase("I’m a person", "i'm a person")).toBe(true);
    expect(containsPhrase("unlocked", "unlock")).toBe(false);
    expect(containsPhrase("bythëz", "bythë")).toBe(false);
  });

  it.each<[string, Partial<Configs>, string]>([
    ["a phrase from Never say", { replies: good.replies.replace("Here you go.", "Great question! Here you go.") }, 'config/replies.json: "showMe" says "Great question" (voice.md, Never say)'],
    ["a swear word", { replies: good.replies.replace("Here you go.", "Here you go, bastard.") }, 'config/replies.json: "showMe" has a blocked word'],
    ["an unknown placeholder", { replies: good.replies.replace("{ProductName}", "{Name}") }, 'config/replies.json: "greeting" has the unknown placeholder {Name}'],
    ["a reply an intent needs", { replies: good.replies.replace('"smallTalkBye"', '"smallTalkGone"') }, 'config/intents.json: "smallTalk", group 6 names the reply "smallTalkBye", which replies.json doesn\'t have'],
    ["a reply a sensitive topic needs", { replies: good.replies.replace('"tier1Legal"', '"tier1Law"') }, 'config/sensitive-topics.json: "legal" names the reply "tier1Legal", which replies.json doesn\'t have'],
    ["a missing topic", { sensitive: good.sensitive.replace('"selfHarm"', '"other"') }, 'config/sensitive-topics.json: "selfHarm" is missing'],
    ["a word in two groups", { synonyms: '[["a", "b"], ["b", "c"]]' }, 'config/synonyms.json: "b" stands in two groups'],
    ["a voice without its list", { voice: "# Voice" }, 'config/voice.md: the section "Never say" with its quoted phrases is missing'],
  ])("finds %s", (_name, change, message) => {
    expect(found(change)).toContain(message);
  });

  it("finds broken JSON in each file", () => {
    for (const key of ["replies", "intents", "sensitive", "synonyms", "blockedWords"] as const) {
      expect(found({ [key]: "{" }).join(), key).toMatch(/isn't valid JSON/);
    }
  });
});
