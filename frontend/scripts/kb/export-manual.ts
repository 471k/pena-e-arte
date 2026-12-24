// Writes every file made from support-kb/:   node scripts/kb/export-manual.ts
// With --check it writes nothing and fails when a committed file isn't what would be written (CI).
import { readFileSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { FRONTEND, loadKb, plain, readConfig, type Audience, type Inline, type KbEntry } from "./kb.ts";
import { MANUAL_PATH, manualFile } from "./manual.ts";

const NOTICE = "GENERATED from support-kb/ by frontend/scripts/kb/export-manual.ts. Don't edit it: change the source and run the script.";

const ROLE_NAME: Record<Audience, string> = {
  guest: "Guest", client: "Client", artist: "Artist", owner: "Owner", admin: "Admin",
};

const quote = (text: string): string => JSON.stringify(text);
const inOneLine = (values: string[]): string => `[${values.map(quote).join(", ")}]`;
const oneBelowTheOther = (values: string[]): string => `[\n${values.map((v) => `      ${quote(v)},\n`).join("")}    ]`;
const texts = (items: Inline[][]): string[] => items.map(plain);

function fields(entry: KbEntry): [string, string][] {
  const roles = `[${entry.audiences.map((a) => ROLE_NAME[a]).join(", ")}]`;
  const related: [string, string][] = entry.related ? [["relatedArticleIds", inOneLine(entry.related)]] : [];
  if (entry.type === "faq") {
    return [["id", quote(entry.id)], ["roles", roles], ["question", quote(entry.title)], ["answer", quote(plain(entry.answer))], ...related];
  }
  return [
    ["id", quote(entry.id)],
    ["roles", roles],
    ["title", quote(entry.title)],
    ...(entry.route === undefined ? [] : [["route", quote(entry.route)] as [string, string]]),
    ["keywords", inOneLine(entry.keywords)],
    ...(entry.suggested ? [["suggested", "true"] as [string, string]] : []),
    ["summary", quote(plain(entry.summary))],
    ["steps", oneBelowTheOther(texts(entry.steps))],
    ...(entry.tips ? [["tips", oneBelowTheOther(texts(entry.tips))] as [string, string]] : []),
    ...(entry.warnings ? [["warnings", oneBelowTheOther(texts(entry.warnings))] as [string, string]] : []),
    ...related,
  ];
}

export function helpContentFile(entries: KbEntry[]): string {
  const published = entries.filter((e) => e.status === "published");
  const used = (Object.keys(ROLE_NAME) as Audience[]).filter((a) => published.some((e) => e.audiences.includes(a)));
  const objects = (type: KbEntry["type"]): string => published
    .filter((e) => e.type === type)
    .map((e) => `  {\n${fields(e).map(([key, value]) => `    ${key}: ${value},\n`).join("")}  },\n`)
    .join("");
  return `// ${NOTICE}
import { HelpRole, type HelpArticle, type FaqItem } from "./help.types";

const { ${used.map((a) => ROLE_NAME[a]).join(", ")} } = HelpRole;

export const HELP_ARTICLES: HelpArticle[] = [
${objects("article")}];

export const FAQ_ITEMS: FaqItem[] = [
${objects("faq")}];
`;
}

/** The replies the browser needs without the server. The rest stay there. */
const REPLIES_IN_THE_BROWSER = ["greeting", "error", "offline"] as const;

export function supportRepliesFile(replies: Record<string, string>): string {
  const lines = REPLIES_IN_THE_BROWSER.map((key) => {
    const text = replies[key];
    if (!text) throw new Error(`support-kb/config/replies.json has no "${key}"`);
    return `  ${key}: ${quote(text.replaceAll("{ProductName}", "TattooOS"))},\n`;
  });
  return `// ${NOTICE}
export const SUPPORT_REPLIES = {
${lines.join("")}} as const;
`;
}

/** Every generated file, by its path in frontend/. */
export function generate(): Map<string, string> {
  const { entries, problems } = loadKb();
  if (problems.length > 0) {
    throw new Error(`support-kb/ has problems; run node scripts/kb/validate.ts\n${problems.map((p) => `${p.file}: ${p.message}`).join("\n")}`);
  }
  return new Map([
    ["src/features/help/helpContent.ts", helpContentFile(entries)],
    ["src/features/help/supportReplies.generated.ts", supportRepliesFile(JSON.parse(readConfig("replies.json")) as Record<string, string>)],
    [`public${MANUAL_PATH}`, manualFile(entries, NOTICE)],
  ]);
}

function readCommitted(path: string): string | null {
  try {
    return readFileSync(join(FRONTEND, path), "utf8").replaceAll("\r\n", "\n");
  } catch {
    return null;
  }
}

/** The generated files that aren't what they should be. */
export const staleFiles = (read: (path: string) => string | null = readCommitted): string[] =>
  [...generate()].filter(([path, text]) => read(path) !== text).map(([path]) => path);

if (import.meta.main) {
  if (process.argv.includes("--check")) {
    const stale = staleFiles();
    if (stale.length > 0) {
      process.stderr.write(`Not what support-kb/ gives: ${stale.join(", ")}\nRun: node scripts/kb/export-manual.ts (in frontend/), and commit the result.\n`);
      process.exit(1);
    }
    process.stdout.write("The generated Help files match support-kb/.\n");
  } else {
    for (const [path, text] of generate()) {
      if (readCommitted(path) === text) continue;
      writeFileSync(join(FRONTEND, path), text);
      process.stdout.write(`written: ${path}\n`);
    }
  }
}
