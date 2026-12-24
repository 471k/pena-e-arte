// The Help text's one source is support-kb/ (docs/claude/architecture.md, "In-App Help Menu"). This module reads it;
// validate.ts checks it and export-manual.ts writes the files made from it. No packages: Node runs these as they are.
import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";

export const REPO_ROOT = resolve(import.meta.dirname, "../../..");
export const FRONTEND = join(REPO_ROOT, "frontend");
export const KB_ROOT = join(REPO_ROOT, "support-kb");

/** Who an article is for. The same five names the assistant's server uses. */
export const AUDIENCES = ["guest", "client", "artist", "owner", "admin"] as const;
export type Audience = (typeof AUDIENCES)[number];

/** The headings articles stand under in the manual's menu, in this order. */
export const TOPICS = [
  "Getting around", "Look around", "Prices and terms", "Your account", "Booking and appointments", "Designs", "Forms", "Clients",
  "Payments and deposits", "Messages and notifications", "Your studio and team", "Your public page", "Plan and billing",
  "Reports and tools", "Studios and subscriptions", "Watching the platform", "Support",
] as const;
export type Topic = (typeof TOPICS)[number];

export interface KbEntry {
  id: string;
  type: "article" | "faq";
  title: string;
  /** Every article has one; a FAQ has none. */
  topic?: Topic;
  audiences: Audience[];
  route?: string;
  keywords: string[];
  /** Ids of articles to read next. Left out when there are none. */
  related?: string[];
  /** Addresses in the manual (#…) that people may still have, and that lead here. */
  manualIds: string[];
  status: "published" | "draft";
  /** Offered before anyone has typed. */
  suggested: boolean;
  /** Names of data-support-target attributes this article can point at. */
  targets: string[];
  summary: Inline[];
  steps: Inline[][];
  tips?: Inline[][];
  warnings?: Inline[][];
  answer: Inline[];
}

/** What a line of text is made of. Nothing else is allowed in an article. */
export type Inline =
  | { kind: "text"; text: string }
  | { kind: "bold"; text: string }
  | { kind: "link"; text: string; href: string };

export interface Problem {
  file: string;
  message: string;
}

const REQUIRED_KEYS = ["id", "type", "title", "audiences", "status"] as const;
const OPTIONAL_KEYS = ["topic", "route", "keywords", "related", "manualIds", "suggested", "targets"] as const;
const KNOWN_KEYS: readonly string[] = [...REQUIRED_KEYS, ...OPTIONAL_KEYS];

// ── Inline text ────────────────────────────────────────────────────────────────────────────────────────────────────

const ESCAPABLE = "\\*_[]<>`#&-+.!()~|";

/** A link goes to a page of the app or to https, never to anything a browser would run. */
export function isAllowedHref(href: string): boolean {
  return /^\/(?!\/)[^\s<>"]*$/.test(href) || /^https:\/\/[^\s<>"]+$/.test(href);
}

export function parseInline(source: string): { parts: Inline[]; errors: string[] } {
  const parts: Inline[] = [];
  const errors: string[] = [];
  let text = "";

  const flush = (): void => {
    if (text) parts.push({ kind: "text", text });
    text = "";
  };
  /** Reads up to `end`, taking back the escapes; null when `end` never comes. */
  const readUntil = (from: number, end: string): { value: string; next: number } | null => {
    let value = "";
    for (let i = from; i < source.length; i++) {
      if (source[i] === "\\" && ESCAPABLE.includes(source[i + 1] ?? "\n")) {
        value += source[++i];
      } else if (source.startsWith(end, i)) {
        return { value, next: i + end.length };
      } else {
        value += source[i];
      }
    }
    return null;
  };

  let i = 0;
  while (i < source.length) {
    const char = source[i]!;
    if (char === "\\" && ESCAPABLE.includes(source[i + 1] ?? "\n")) {
      text += source[i + 1];
      i += 2;
    } else if (source.startsWith("**", i)) {
      const bold = readUntil(i + 2, "**");
      if (!bold || !bold.value.trim()) {
        errors.push("** without its other **");
        break;
      }
      flush();
      parts.push({ kind: "bold", text: bold.value });
      i = bold.next;
    } else if (char === "[") {
      const label = readUntil(i + 1, "]");
      const target = label && source[label.next] === "(" ? readUntil(label.next + 1, ")") : null;
      if (!label || !target) {
        errors.push("[ that doesn't start a link: write \\[");
        break;
      }
      if (!isAllowedHref(target.value)) errors.push(`link to "${target.value}": only a page of the app (/…) or https://`);
      flush();
      parts.push({ kind: "link", text: label.value, href: target.value });
      i = target.next;
    } else if ("*]<>`".includes(char)) {
      errors.push(`${char} would read as markup: write \\${char}`);
      break;
    } else {
      if (char === "&" && /^&(#\d+|#x[\da-f]+|\w+);/i.test(source.slice(i))) errors.push("& that starts an HTML code: write \\&");
      text += char;
      i++;
    }
  }
  flush();
  return { parts, errors };
}

/** The text a person reads, without its markup. */
export const plain = (parts: Inline[]): string => parts.map((p) => p.text).join("");

/** Writes plain text so that parseInline gives exactly the same text back. */
export function escapeInline(text: string): string {
  return text
    .replace(/[\\*[\]<>`]/g, "\\$&")
    .replace(/&(?=(#\d+|#x[\da-f]+|\w+);)/gi, "\\&")
    .replace(/(^|[\s("])_(?=\S)/g, "$1\\_")
    .replace(/^(#{1,6}\s|[-+]\s)/, "\\$1")
    .replace(/^(\d+)([.)]\s)/, "$1\\$2");
}

// ── One file ───────────────────────────────────────────────────────────────────────────────────────────────────────

/** Front matter values are JSON (so valid YAML too), or a bare word such as `published`. */
function parseValue(raw: string): unknown {
  if (/^[a-z][a-z0-9-]*$/.test(raw) && raw !== "true" && raw !== "false" && raw !== "null") return raw;
  return JSON.parse(raw);
}

const isTextList = (value: unknown): value is string[] =>
  Array.isArray(value) && value.every((v) => typeof v === "string" && v.trim() !== "");

export function parseEntry(file: string, source: string): { entry: KbEntry | null; problems: Problem[] } {
  const problems: Problem[] = [];
  const fail = (message: string): void => void problems.push({ file, message });

  const lines = source.replaceAll("\r\n", "\n").split("\n");
  const end = lines.indexOf("---", 1);
  if (lines[0] !== "---" || end === -1) {
    fail("must start with front matter between two --- lines");
    return { entry: null, problems };
  }

  const front = new Map<string, unknown>();
  for (const line of lines.slice(1, end)) {
    const match = /^([a-zA-Z]+): (.+)$/.exec(line);
    if (!match) {
      fail(`front matter line isn't "key: value": ${line}`);
      continue;
    }
    const [, key, raw] = match as unknown as [string, string, string];
    if (!KNOWN_KEYS.includes(key)) fail(`unknown key "${key}"`);
    if (front.has(key)) fail(`key "${key}" stands twice`);
    try {
      front.set(key, parseValue(raw));
    } catch {
      fail(`the value of "${key}" isn't valid: put text in "quotes"`);
    }
  }
  for (const key of REQUIRED_KEYS) if (!front.has(key)) fail(`missing key "${key}"`);

  const text = (key: string): string => {
    const value = front.get(key);
    if (value !== undefined && (typeof value !== "string" || !value.trim())) fail(`"${key}" must be text`);
    return typeof value === "string" ? value : "";
  };
  const list = (key: string): string[] => {
    const value = front.get(key);
    if (value === undefined) return [];
    if (!isTextList(value)) fail(`"${key}" must be a list of texts`);
    else if (new Set(value).size !== value.length) fail(`"${key}" names something twice`);
    return isTextList(value) ? value : [];
  };

  const type = text("type");
  if (type !== "article" && type !== "faq") fail(`type "${type}" isn't article or faq`);
  const status = text("status");
  if (status !== "published" && status !== "draft") fail(`status "${status}" isn't published or draft`);
  const audiences = list("audiences");
  if (front.has("audiences") && audiences.length === 0) fail("at least one audience");
  for (const audience of audiences) {
    if (!(AUDIENCES as readonly string[]).includes(audience)) fail(`unknown audience "${audience}"`);
  }
  const route = front.has("route") ? text("route") : undefined;
  if (route !== undefined && !/^\/(?!\/)\S*$/.test(route)) fail(`route "${route}" isn't a page of the app`);
  if (type === "article" && !front.has("keywords")) fail('missing key "keywords"');
  const topic = front.has("topic") ? text("topic") : undefined;
  if (type === "article" && topic === undefined) fail('missing key "topic"');
  if (type === "faq" && topic !== undefined) fail("a faq has no topic");
  if (topic !== undefined && !(TOPICS as readonly string[]).includes(topic)) fail(`unknown topic "${topic}"`);
  const manualIds = list("manualIds");
  for (const id of manualIds) if (!/^[a-z][a-z0-9-]*$/.test(id)) fail(`manualIds: "${id}" isn't an address in the manual`);
  const suggested = front.get("suggested") ?? false;
  if (typeof suggested !== "boolean") fail('"suggested" must be true or false');

  // Body: "## Name" and then one paragraph (Summary, Answer) or a list, one line for each item.
  const sections = new Map<string, string[]>();
  let current: string[] | null = null;
  for (const line of lines.slice(end + 1)) {
    if (line.startsWith("## ")) {
      const name = line.slice(3).trim();
      if (sections.has(name)) fail(`section "${name}" stands twice`);
      current = [];
      sections.set(name, current);
    } else if (line.trim()) {
      if (!current) fail(`text before the first section: ${line.slice(0, 40)}`);
      current?.push(line);
    }
  }
  const allowed = type === "faq" ? ["Answer"] : ["Summary", "Steps", "Tips", "Warnings"];
  for (const name of sections.keys()) if (!allowed.includes(name)) fail(`unknown section "${name}"`);
  if ([...sections.keys()].join() !== allowed.filter((n) => sections.has(n)).join()) fail(`sections in this order: ${allowed.join(", ")}`);

  const inline = (where: string, line: string): Inline[] => {
    const { parts, errors } = parseInline(line);
    for (const error of errors) fail(`${where}: ${error}`);
    return parts;
  };
  const paragraph = (name: string): Inline[] => {
    const body = sections.get(name);
    if (!body?.length) fail(`missing section "${name}"`);
    if ((body?.length ?? 0) > 1) fail(`"${name}" is one paragraph on one line`);
    const line = body?.[0] ?? "";
    if (/^(#|[-+]\s|\d+[.)]\s)/.test(line)) fail(`"${name}" is a paragraph, not a list or a heading`);
    return inline(name, line);
  };
  const items = (name: string, numbered: boolean): Inline[][] | undefined => {
    const body = sections.get(name);
    if (!body) return undefined;
    if (body.length === 0) fail(`section "${name}" is empty: leave it out`);
    return body.map((line, i) => {
      const marker = numbered ? `${i + 1}. ` : "- ";
      if (!line.startsWith(marker)) fail(`"${name}", line ${i + 1} must start with "${marker}"`);
      const item = line.slice(marker.length);
      if (!item.trim() || item !== item.trim()) fail(`"${name}", line ${i + 1} is empty or has spaces around it`);
      if (/^(#{1,6}\s|[-+]\s|\d+[.)]\s)/.test(item)) fail(`"${name}", line ${i + 1} starts like a list or a heading: put \\ before it`);
      return inline(`"${name}", line ${i + 1}`, item);
    });
  };

  const summary = type === "article" ? paragraph("Summary") : [];
  const steps = type === "article" ? items("Steps", true) : [];
  if (!steps) fail('missing section "Steps"');
  const answer = type === "faq" ? paragraph("Answer") : [];
  const tips = items("Tips", false);
  const warnings = items("Warnings", false);

  if (problems.length > 0) return { entry: null, problems };
  return {
    entry: {
      id: text("id"), type: type as KbEntry["type"], title: text("title"),
      ...(topic === undefined ? {} : { topic: topic as Topic }), audiences: audiences as Audience[],
      ...(route === undefined ? {} : { route }),
      keywords: list("keywords"),
      ...(front.has("related") ? { related: list("related") } : {}), manualIds,
      status: status as KbEntry["status"], suggested: suggested as boolean, targets: list("targets"),
      summary, steps: steps ?? [], ...(tips ? { tips } : {}), ...(warnings ? { warnings } : {}), answer,
    },
    problems,
  };
}

/** The file for an entry: what parseEntry reads back unchanged. */
export function formatEntry(entry: KbEntry): string {
  const write = (parts: Inline[]): string => parts.map((p) =>
    p.kind === "bold" ? `**${escapeInline(p.text)}**`
      : p.kind === "link" ? `[${escapeInline(p.text)}](${p.href})`
        : escapeInline(p.text)).join("");
  const list = (values: string[]): string => `[${values.map((v) => JSON.stringify(v)).join(", ")}]`;
  const front = [
    `id: ${entry.id}`,
    `type: ${entry.type}`,
    `title: ${JSON.stringify(entry.title)}`,
    ...(entry.topic === undefined ? [] : [`topic: ${JSON.stringify(entry.topic)}`]),
    `audiences: ${list(entry.audiences)}`,
    ...(entry.route === undefined ? [] : [`route: ${JSON.stringify(entry.route)}`]),
    ...(entry.type === "article" || entry.keywords.length ? [`keywords: ${list(entry.keywords)}`] : []),
    ...(entry.related === undefined ? [] : [`related: ${list(entry.related)}`]),
    ...(entry.manualIds.length ? [`manualIds: ${list(entry.manualIds)}`] : []),
    `status: ${entry.status}`,
    ...(entry.suggested ? ["suggested: true"] : []),
    ...(entry.targets.length ? [`targets: ${list(entry.targets)}`] : []),
  ];
  const body = entry.type === "faq"
    ? [["Answer", write(entry.answer)]]
    : [
      ["Summary", write(entry.summary)],
      ["Steps", entry.steps.map((s, i) => `${i + 1}. ${write(s)}`).join("\n")],
      ...(entry.tips ? [["Tips", entry.tips.map((t) => `- ${write(t)}`).join("\n")]] : []),
      ...(entry.warnings ? [["Warnings", entry.warnings.map((w) => `- ${write(w)}`).join("\n")]] : []),
    ];
  return `---\n${front.join("\n")}\n---\n\n${body.map(([name, text]) => `## ${name}\n\n${text}`).join("\n\n")}\n`;
}

// ── The whole folder ───────────────────────────────────────────────────────────────────────────────────────────────

export interface KbOrder {
  articles: string[];
  faqs: string[];
}

export interface Kb {
  /** Every entry that could be read, articles first, in the order people see them (config/order.json). */
  entries: KbEntry[];
  order: KbOrder;
  problems: Problem[];
}

export const readConfig = (name: string, root: string = KB_ROOT): string =>
  readFileSync(join(root, "config", name), "utf8").replaceAll("\r\n", "\n");

export function loadKb(root: string = KB_ROOT): Kb {
  const problems: Problem[] = [];
  const byId = new Map<string, KbEntry>();

  for (const name of readdirSync(join(root, "en")).sort()) {
    const file = `en/${name}`;
    if (!name.endsWith(".md")) {
      problems.push({ file, message: "only .md files belong here" });
      continue;
    }
    const { entry, problems: found } = parseEntry(file, readFileSync(join(root, "en", name), "utf8"));
    problems.push(...found);
    if (!entry) continue;
    if (byId.has(entry.id)) problems.push({ file, message: `id "${entry.id}" is used twice` });
    if (`${entry.id}.md` !== name) problems.push({ file, message: `the id "${entry.id}" isn't the file's name` });
    byId.set(entry.id, entry);
  }

  const order: KbOrder = { articles: [], faqs: [] };
  try {
    const raw = JSON.parse(readConfig("order.json", root)) as Partial<KbOrder>;
    if (!isTextList(raw.articles) || !isTextList(raw.faqs)) throw new Error("needs the lists articles and faqs");
    order.articles = raw.articles;
    order.faqs = raw.faqs;
  } catch (error) {
    problems.push({ file: "config/order.json", message: error instanceof Error ? error.message : String(error) });
  }

  const entries: KbEntry[] = [];
  const placed = new Set<string>();
  for (const [ids, type] of [[order.articles, "article"], [order.faqs, "faq"]] as const) {
    for (const id of ids) {
      const entry = byId.get(id);
      if (placed.has(id)) problems.push({ file: "config/order.json", message: `"${id}" stands twice` });
      else if (!entry) problems.push({ file: "config/order.json", message: `"${id}" has no readable file in en/` });
      else if (entry.type !== type) problems.push({ file: "config/order.json", message: `"${id}" is a ${entry.type}, not a ${type}` });
      else entries.push(entry);
      placed.add(id);
    }
  }
  for (const id of byId.keys()) {
    if (!placed.has(id)) problems.push({ file: `en/${id}.md`, message: "isn't in config/order.json, which says where it stands" });
  }
  return { entries, order, problems };
}
