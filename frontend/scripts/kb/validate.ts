// Checks everything in support-kb/:   node scripts/kb/validate.ts   (CI runs it; it writes nothing)
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";
import { AUDIENCES, FRONTEND, KB_ROOT, loadKb, readConfig, type Inline, type KbEntry, type Problem } from "./kb.ts";
import { MANUAL_PATH } from "./manual.ts";

type Json = Record<string, unknown>;

const isObject = (value: unknown): value is Json => typeof value === "object" && value !== null && !Array.isArray(value);
const isTexts = (value: unknown): value is string[] =>
  Array.isArray(value) && value.length > 0 && value.every((v) => typeof v === "string" && v.trim() !== "");

/** The placeholders a reply may carry; the server fills them in. */
const PLACEHOLDERS = ["{ProductName}", "{StudioOffer}"];

/** Matches a phrase on word boundaries, whatever its case and whichever apostrophe it has. */
export function containsPhrase(text: string, phrase: string): boolean {
  const normal = (s: string): string => s.toLowerCase().replaceAll("’", "'");
  const escaped = normal(phrase).replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
  return new RegExp(`(?<![\\p{L}\\p{N}])${escaped}(?![\\p{L}\\p{N}])`, "u").test(normal(text));
}

/** The quoted phrases under "## Never say" in voice.md. */
export function neverSay(voice: string): string[] {
  const section = /^## Never say\n([\s\S]*?)(?=^## |(?![\s\S]))/m.exec(voice)?.[1] ?? "";
  return [...section.matchAll(/"([^"]+)"/g)].map((m) => m[1]!.replace(/!$/, ""));
}

export interface Configs {
  voice: string;
  replies: string;
  intents: string;
  sensitive: string;
  synonyms: string;
  blockedWords: string;
}

export function readConfigs(root: string = KB_ROOT): Configs {
  return {
    voice: readConfig("voice.md", root),
    replies: readConfig("replies.json", root),
    intents: readConfig("intents.json", root),
    sensitive: readConfig("sensitive-topics.json", root),
    synonyms: readConfig("synonyms.json", root),
    blockedWords: readConfig("blocked-words.json", root),
  };
}

export function validateConfigs(configs: Configs): Problem[] {
  const problems: Problem[] = [];
  const fail = (file: string, message: string): void => void problems.push({ file: `config/${file}`, message });
  const parse = (file: string, source: string): unknown => {
    try {
      return JSON.parse(source);
    } catch (error) {
      fail(file, `isn't valid JSON: ${error instanceof Error ? error.message : String(error)}`);
      return undefined;
    }
  };

  const banned = neverSay(configs.voice);
  if (banned.length < 5) fail("voice.md", 'the section "Never say" with its quoted phrases is missing');

  const blocked = parse("blocked-words.json", configs.blockedWords);
  if (blocked !== undefined && !isTexts(blocked)) fail("blocked-words.json", "must be a list of words");
  const blockedWords = isTexts(blocked) ? blocked : [];

  const replies = parse("replies.json", configs.replies);
  const replyKeys = new Set<string>();
  if (replies !== undefined && !isObject(replies)) fail("replies.json", "must be an object of texts");
  if (isObject(replies)) {
    for (const [key, text] of Object.entries(replies)) {
      replyKeys.add(key);
      if (typeof text !== "string" || !text.trim()) {
        fail("replies.json", `"${key}" must be text`);
        continue;
      }
      for (const phrase of banned) if (containsPhrase(text, phrase)) fail("replies.json", `"${key}" says "${phrase}" (voice.md, Never say)`);
      for (const word of blockedWords) if (containsPhrase(text, word)) fail("replies.json", `"${key}" has a blocked word`);
      for (const placeholder of text.match(/\{[^}]*\}/g) ?? []) {
        if (!PLACEHOLDERS.includes(placeholder)) fail("replies.json", `"${key}" has the unknown placeholder ${placeholder}`);
      }
    }
  }
  const needsReply = (file: string, where: string, key: unknown): void => {
    if (typeof key !== "string" || !replyKeys.has(key)) fail(file, `${where} names the reply "${String(key)}", which replies.json doesn't have`);
  };

  const intents = parse("intents.json", configs.intents);
  if (intents !== undefined && !isObject(intents)) fail("intents.json", "must be an object");
  if (isObject(intents)) {
    for (const [name, intent] of Object.entries(intents)) {
      if (!isObject(intent) || (intent.match !== "contains" && intent.match !== "wholeMessage")) {
        fail("intents.json", `"${name}" needs match: contains or wholeMessage`);
        continue;
      }
      if (intent.groups === undefined) {
        if (!isTexts(intent.phrases)) fail("intents.json", `"${name}" needs phrases`);
        if (intent.wholeMessagePhrases !== undefined && !isTexts(intent.wholeMessagePhrases)) fail("intents.json", `"${name}": wholeMessagePhrases must be texts`);
        // "yes" has no reply of its own: it answers the assistant's last offer.
        if (intent.reply !== undefined || name !== "yes") needsReply("intents.json", `"${name}"`, intent.reply);
      } else if (!Array.isArray(intent.groups) || intent.groups.length === 0) {
        fail("intents.json", `"${name}": groups must be a list`);
      } else {
        intent.groups.forEach((group: unknown, i) => {
          if (!isObject(group) || !isTexts(group.phrases)) fail("intents.json", `"${name}", group ${i + 1} needs phrases`);
          else needsReply("intents.json", `"${name}", group ${i + 1}`, group.reply);
        });
      }
    }
    for (const name of ["identity", "handoff", "yes", "smallTalk"]) if (!(name in intents)) fail("intents.json", `"${name}" is missing`);
  }

  const sensitive = parse("sensitive-topics.json", configs.sensitive);
  if (sensitive !== undefined && !isObject(sensitive)) fail("sensitive-topics.json", "must be an object");
  if (isObject(sensitive)) {
    for (const [name, topic] of Object.entries(sensitive)) {
      if (!isObject(topic) || typeof topic.teamOnly !== "boolean" || !isTexts(topic.en) || !isTexts(topic.sq)
        || (topic.except !== undefined && !isTexts(topic.except))) {
        fail("sensitive-topics.json", `"${name}" needs reply, teamOnly, en and sq`);
        continue;
      }
      needsReply("sensitive-topics.json", `"${name}"`, topic.reply);
    }
    for (const name of ["medical", "emergency", "selfHarm", "legal", "harassment", "policy"]) {
      if (!(name in sensitive)) fail("sensitive-topics.json", `"${name}" is missing`);
    }
  }

  const synonyms = parse("synonyms.json", configs.synonyms);
  if (synonyms !== undefined && (!Array.isArray(synonyms) || !synonyms.every((g) => isTexts(g) && g.length > 1))) {
    fail("synonyms.json", "must be a list of groups with at least two words each");
  } else if (Array.isArray(synonyms)) {
    const seen = new Set<string>();
    for (const word of (synonyms as string[][]).flat()) {
      if (word !== word.toLowerCase()) fail("synonyms.json", `"${word}" must be in lower case`);
      if (seen.has(word)) fail("synonyms.json", `"${word}" stands in two groups`);
      seen.add(word);
    }
  }
  return problems;
}

/** Every data-support-target name the app's pages carry. */
export function targetNames(folder: string = join(FRONTEND, "src")): Set<string> {
  const names = new Set<string>();
  for (const item of readdirSync(folder, { withFileTypes: true })) {
    const path = join(folder, item.name);
    if (item.isDirectory()) {
      if (item.name !== "__tests__") for (const name of targetNames(path)) names.add(name);
    } else if (item.name.endsWith(".tsx")) {
      for (const match of readFileSync(path, "utf8").matchAll(/data-support-target="([^"]+)"/g)) names.add(match[1]!);
    }
  }
  return names;
}

/** Every link in an entry's text. */
export const linksIn = (entry: KbEntry): string[] =>
  [entry.summary, ...entry.steps, ...(entry.tips ?? []), ...(entry.warnings ?? []), entry.answer]
    .flat()
    .flatMap((part: Inline) => (part.kind === "link" ? [part.href] : []));

/** What the Help window offers before anyone has typed: too few looks empty, too many is a list nobody reads. */
export function suggestedProblems(entries: KbEntry[]): Problem[] {
  return AUDIENCES.flatMap((audience) => {
    const count = entries.filter((e) => e.suggested && e.status === "published" && e.audiences.includes(audience)).length;
    return count >= 6 && count <= 10 ? [] : [{ file: "en/", message: `${count} suggested article(s) for "${audience}", should be 6 to 10` }];
  });
}

export function validateAll(root: string = KB_ROOT): Problem[] {
  const { entries, problems } = loadKb(root);
  const articles = new Map(entries.filter((e) => e.type === "article").map((e) => [e.id, e]));
  const targets = targetNames();
  const inManual = new Set(entries.filter((e) => e.status === "published").map((e) => e.id));
  const oldIds = new Set<string>();
  for (const entry of entries) {
    const fail = (message: string): void => void problems.push({ file: `en/${entry.id}.md`, message });
    for (const id of entry.related ?? []) {
      const related = articles.get(id);
      if (!related) fail(`related article "${id}" doesn't exist`);
      else if (entry.status === "published" && related.status !== "published") fail(`related article "${id}" is a draft`);
      if (id === entry.id) fail("names itself as related");
    }
    for (const id of entry.manualIds) {
      if (inManual.has(id) || oldIds.has(id)) fail(`manualIds: "${id}" is already an address in the manual`);
      oldIds.add(id);
    }
    for (const href of linksIn(entry)) {
      const [path, id] = href.split("#");
      if (path === MANUAL_PATH && id && !inManual.has(id)) fail(`links to "#${id}", which isn't in the manual`);
    }
    for (const target of entry.targets) if (!targets.has(target)) fail(`no element has data-support-target="${target}"`);
  }
  problems.push(...suggestedProblems(entries));
  let configs: Configs;
  try {
    configs = readConfigs(root);
  } catch (error) {
    return [...problems, { file: "config/", message: error instanceof Error ? error.message : String(error) }];
  }
  return [...problems, ...validateConfigs(configs)];
}

if (import.meta.main) {
  const problems = validateAll();
  if (problems.length > 0) {
    process.stderr.write(`${problems.map((p) => `support-kb/${p.file}: ${p.message}`).join("\n")}\n\n${problems.length} problem(s).\n`);
    process.exit(1);
  }
  const { entries } = loadKb();
  process.stdout.write(`support-kb/ is fine: ${entries.filter((e) => e.type === "article").length} articles, ${entries.filter((e) => e.type === "faq").length} FAQs.\n`);
}
