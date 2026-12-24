// After the words of an article change:   node scripts/kb/fact-check.ts <git-ref> [id…]
// Compares each article in support-kb/en/ with the one at that ref and fails when a fact may have changed: a number, a
// label, a link, a step, a condition, or a sentence about money, deletion or consent. It can't judge meaning, so a
// person (or a helper that didn't write the text) still reads the pairs. It writes nothing.
import { execFileSync } from "node:child_process";
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { KB_ROOT, parseEntry, plain, REPO_ROOT, type Inline, type KbEntry } from "./kb.ts";

/** These say something a studio or a client can hold us to: they never change with the tone. */
const PROTECTED = /\b(refund|cancel|deposit|trial|price|priced|pricing|cost|fee|charge|charged|launch offer|offer|discount|deletes?|deleted|deleting|deletion|erase|erased|erasure|consent)/i;
const UNTOUCHED_ARTICLES = new Set(["legal-documents"]);
const CONDITIONS = ["at least", "at most", "only", "never", "always", "unless", "until", "before", "after", "within", "not", "no", "can", "must", "may"];
const NUMBER_WORDS = "two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|twenty|thirty|fifty|hundred|half|once|twice";
const MONTHS = "jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|june?|july?|aug(?:ust)?|sep(?:tember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?";

/** "can't" and "cannot" are the same condition: count them as "can not". */
const spelledOut = (text: string): string => text.toLowerCase().replaceAll("’", "'")
  .replace(/\bcannot\b/g, "can not").replace(/\bcan't\b/g, "can not").replace(/\bwon't\b/g, "will not").replace(/n't\b/g, " not");

const count = (items: string[]): Map<string, number> => {
  const counts = new Map<string, number>();
  for (const item of items) counts.set(item, (counts.get(item) ?? 0) + 1);
  return counts;
};
const matches = (text: string, pattern: RegExp): string[] => [...text.matchAll(pattern)].map((m) => m[1] ?? m[0]);

export const sentences = (text: string): string[] => text.split(/(?<=[.!?:;]["')]?)\s+(?=["'(A-ZÇË0-9])/).map((s) => s.trim()).filter(Boolean);

function facts(parts: Inline[]): Record<string, string[]> {
  const text = plain(parts);
  const words = spelledOut(text);
  return {
    number: [
      ...matches(text, /\d+(?:[.,:]\d+)*%?/g),
      ...matches(words, new RegExp(`\\b(?:${NUMBER_WORDS})\\b`, "g")),
      ...matches(words, new RegExp(`\\d\\s+(${MONTHS})\\b`, "g")),
    ],
    label: matches(text, /"([^"]+)"/g),
    bold: parts.filter((p) => p.kind === "bold").map((p) => p.text),
    link: parts.flatMap((p) => (p.kind === "link" ? [p.href] : [])),
    condition: CONDITIONS.flatMap((word) => matches(words, new RegExp(`\\b${word}\\b`, "g"))),
  };
}

function compareText(where: string, before: Inline[], after: Inline[]): string[] {
  const problems: string[] = [];
  const [old, now] = [facts(before), facts(after)];
  for (const kind of Object.keys(old)) {
    const [a, b] = [count(old[kind]!), count(now[kind]!)];
    for (const item of new Set([...a.keys(), ...b.keys()])) {
      const [x, y] = [a.get(item) ?? 0, b.get(item) ?? 0];
      if (x !== y) problems.push(`${where}: ${kind} "${item}" stood ${x} time(s), now ${y}`);
    }
  }
  const text = plain(after);
  for (const sentence of sentences(plain(before))) {
    if (PROTECTED.test(sentence) && !text.includes(sentence)) problems.push(`${where}: this sentence never changes: ${sentence}`);
  }
  return problems;
}

/** What may have changed between two versions of an article; empty when only its tone did. */
export function changedFacts(before: KbEntry, after: KbEntry): string[] {
  const problems: string[] = [];
  const fixed = (e: KbEntry): Record<string, unknown> => ({
    id: e.id, type: e.type, title: e.title, topic: e.topic, audiences: e.audiences, route: e.route, keywords: e.keywords,
    related: e.related, manualIds: e.manualIds, status: e.status, targets: e.targets,
  });
  const [a, b] = [fixed(before), fixed(after)];
  for (const key of Object.keys(a)) if (JSON.stringify(a[key]) !== JSON.stringify(b[key])) problems.push(`"${key}" changed`);

  const lists = (e: KbEntry): Record<string, Inline[][]> => ({
    Summary: e.type === "article" ? [e.summary] : [], Steps: e.steps, Tips: e.tips ?? [], Warnings: e.warnings ?? [], Answer: e.type === "faq" ? [e.answer] : [],
  });
  const [old, now] = [lists(before), lists(after)];
  for (const name of Object.keys(old)) {
    if (old[name]!.length !== now[name]!.length) {
      problems.push(`${name}: ${old[name]!.length} item(s), now ${now[name]!.length}`);
      continue;
    }
    old[name]!.forEach((item, i) => problems.push(...compareText(old[name]!.length > 1 ? `${name} ${i + 1}` : name, item, now[name]![i]!)));
  }
  if (UNTOUCHED_ARTICLES.has(before.id) && JSON.stringify(old) !== JSON.stringify(now)) problems.push("this article never changes");
  return problems;
}

function main(): void {
  const [ref, ...ids] = process.argv.slice(2);
  if (!ref || !/^[\w./-]+$/.test(ref)) {
    process.stderr.write("usage: node scripts/kb/fact-check.ts <git-ref> [id…]\n");
    process.exit(2);
  }
  const git = (...args: string[]): string => execFileSync("git", args, { cwd: REPO_ROOT, encoding: "utf8", maxBuffer: 64 * 1024 * 1024 });
  const before = new Set(git("ls-tree", "--name-only", ref, "support-kb/en/").split("\n").filter(Boolean).map((p) => p.slice("support-kb/en/".length)));
  let bad = 0;
  let compared = 0;
  for (const name of readdirSync(join(KB_ROOT, "en")).sort()) {
    if (ids.length > 0 && !ids.includes(name.replace(/\.md$/, ""))) continue;
    if (!before.delete(name)) continue; // a new article has nothing to be compared with
    const source = readFileSync(join(KB_ROOT, "en", name), "utf8").replaceAll("\r\n", "\n");
    const old = git("show", `${ref}:support-kb/en/${name}`);
    if (old === source) continue;
    compared++;
    const [a, b] = [parseEntry(name, old), parseEntry(name, source)];
    const problems = a.entry && b.entry ? changedFacts(a.entry, b.entry) : [...a.problems, ...b.problems].map((p) => p.message);
    if (problems.length > 0) {
      bad++;
      process.stdout.write(`${name}\n${problems.map((p) => `  ${p}`).join("\n")}\n`);
    }
  }
  if (ids.length === 0) for (const gone of before) {
    bad++;
    process.stdout.write(`${gone}: gone\n`);
  }
  process.stdout.write(`${compared} changed article(s) compared with ${ref}, ${bad} with a problem.\n`);
  if (bad > 0) process.exit(1);
}

if (import.meta.main) main();
