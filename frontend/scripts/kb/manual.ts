// The user manual (frontend/public/user-manual/index.html), made from support-kb/ and manual-template.html.
import { readFileSync } from "node:fs";
import { join } from "node:path";
import { AUDIENCES, TOPICS, type Audience, type Inline, type KbEntry } from "./kb.ts";

const PART: Record<Audience, { badge: string; tab: string; title: string; people: string }> = {
  guest: { badge: "Guest", tab: "Guest", title: "For visitors", people: "visitors" },
  client: { badge: "Client", tab: "Client", title: "For clients", people: "clients" },
  artist: { badge: "Artist", tab: "Artist", title: "For artists", people: "artists" },
  owner: { badge: "Owner", tab: "Owner", title: "For studio owners", people: "studio owners" },
  admin: { badge: "Admin", tab: "Admin", title: "For the TattooOS team", people: "the TattooOS team" },
};

/** The one section with all questions; the address people already have. */
const FAQ_SECTION = "ref-faq";
export const MANUAL_PATH = "/user-manual/index.html";

const EMAIL = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/g;

const attribute = (text: string): string =>
  text.replaceAll("&", "&amp;").replaceAll("<", "&lt;").replaceAll(">", "&gt;").replaceAll('"', "&quot;");

/** Text for the page. Cloudflare rewrites anything that looks like an address unless it stands between these markers. */
export const escapeHtml = (text: string): string =>
  attribute(text).replace(EMAIL, (address) => `<!--email_off-->${address}<!--/email_off-->`);

const inline = (parts: Inline[]): string => parts.map((part) => {
  if (part.kind === "text") return escapeHtml(part.text);
  if (part.kind === "bold") return `<span class="step-title">${escapeHtml(part.text)}</span>`;
  // A link to the manual itself stays on the page.
  const href = part.href.startsWith(`${MANUAL_PATH}#`) ? part.href.slice(MANUAL_PATH.length) : part.href;
  return `<a href="${attribute(href)}">${escapeHtml(part.text)}</a>`;
}).join("");

const listItems = (items: Inline[][]): string => items.map((item) => `<li>${inline(item)}</li>`).join("\n");

/** Whose part an article is printed in: the first of its audiences, in the manual's order. */
export const partOf = (entry: KbEntry): Audience => AUDIENCES.find((a) => entry.audiences.includes(a))!;

const inWords = (items: string[]): string =>
  items.length < 2 ? items.join("") : `${items.slice(0, -1).join(", ")} and ${items.at(-1)}`;

const seeAlso = (entry: KbEntry, titles: Map<string, string>): string | null => {
  if (!entry.related?.length) return null;
  return `See also: ${entry.related.map((id) => `<a href="#${id}">${escapeHtml(titles.get(id) ?? id)}</a>`).join(", ")}`;
};
const anchors = (entry: KbEntry): string => entry.manualIds.map((id) => `<span class="anchor" id="${id}"></span>\n`).join("");

function articleSection(entry: KbEntry, titles: Map<string, string>): string {
  const part = partOf(entry);
  const others = AUDIENCES.filter((a) => a !== part && entry.audiences.includes(a)).map((a) => PART[a].people);
  // A route with a :parameter is a page of one payment or client; there is nothing to open without it.
  const open = entry.route && !entry.route.includes(":") ? `<a href="${attribute(entry.route)}">Open this page</a>` : null;
  const footer = [open, seeAlso(entry, titles)].filter((line) => line !== null);
  const box = (kind: string, title: string, items: Inline[][] | undefined): string => (items
    ? `<div class="callout callout-${kind}"><strong>${title}</strong>\n<ul>\n${listItems(items)}\n</ul></div>\n` : "");
  return `<section id="${entry.id}" data-role="${part}">
${anchors(entry)}<h2><span class="role-badge role-${part}">${PART[part].badge}</span> ${escapeHtml(entry.title)}</h2>
${others.length ? `<p class="also-for">Also for ${inWords(others)}.</p>\n` : ""}<p>${inline(entry.summary)}</p>
<h3>Steps</h3>
<ol class="steps">
${listItems(entry.steps)}
</ol>
${box("tip", "Good to know", entry.tips)}${box("warn", "Careful", entry.warnings)}${footer.length ? `<div class="crosslinks">${footer.join(" · ")}</div>\n` : ""}</section>
`;
}

function faqSection(faqs: KbEntry[], titles: Map<string, string>): string {
  const one = (entry: KbEntry): string => {
    const footer = [
      `For ${inWords(AUDIENCES.filter((a) => entry.audiences.includes(a)).map((a) => PART[a].people))}`,
      seeAlso(entry, titles),
    ].filter((line) => line !== null);
    return `<div class="faq">\n${anchors(entry)}<h3 id="${entry.id}">${escapeHtml(entry.title)}</h3>
<p>${inline(entry.answer)}</p>
<div class="crosslinks">${footer.join(" · ")}</div>\n</div>\n`;
  };
  return `<section id="${FAQ_SECTION}" data-role="reference">\n<h2>Questions and answers</h2>\n${faqs.map(one).join("")}</section>\n`;
}

const INTRO = `<section id="intro" data-role="intro">
<h1>TattooOS — User Manual</h1>
<p class="lede">TattooOS is a booking and studio app for tattoo studios. Studios run their bookings, deposits, forms, designs and clients with it, and people find an artist and book a session.</p>
<h3>How to use this manual</h3>
<p>Pick who you are in the menu, then a topic, then the page you want. Or search the whole manual with <kbd>Ctrl</kbd>+<kbd>K</kbd> (<kbd>Cmd</kbd>+<kbd>K</kbd> on a Mac). New here? Start with <a href="#who-can-do-what">Who can do what</a>.</p>
<p>Signed in to the app? You have the same articles in <span class="step-title">Help</span>, the question mark at the top.</p>
</section>
`;

const link = (id: string, title: string): string => `<li><a href="#${id}" data-nav-link>${escapeHtml(title)}</a></li>`;

function menuSection(title: string, links: string[], open: boolean): string {
  return `      <div class="nav-section">
        <button type="button" class="nav-section-toggle" aria-expanded="${open}">${escapeHtml(title)} <span class="chev" aria-hidden="true">▾</span></button>
        <ul class="nav-section-list${open ? "" : " collapsed"}">
${links.map((l) => `          ${l}`).join("\n")}
        </ul>
      </div>`;
}

const byTopic = (articles: KbEntry[]): { topic: string; articles: KbEntry[] }[] =>
  TOPICS.map((topic) => ({ topic, articles: articles.filter((a) => a.topic === topic) })).filter((t) => t.articles.length > 0);

export function manualFile(entries: KbEntry[], notice: string, template: string = readTemplate()): string {
  const published = entries.filter((e) => e.status === "published");
  const articles = published.filter((e) => e.type === "article");
  const faqs = published.filter((e) => e.type === "faq");
  const titles = new Map(published.map((e) => [e.id, e.title]));

  const tab = (role: string, name: string, on: boolean): string =>
    `      <button type="button" class="role-tab" data-role="${role}" role="tab" aria-selected="${on}">${name}</button>`;
  const group = (role: string, on: boolean, sections: string[]): string =>
    `    <div class="role-nav-group${on ? " active" : ""}" data-role="${role}">\n${sections.join("\n")}\n    </div>`;
  const menu = [
    '    <div class="role-tabs" role="tablist" aria-label="Who you are">',
    ...AUDIENCES.map((a, i) => tab(a, PART[a].tab, i === 0)),
    tab("reference", "FAQ", false),
    "    </div>\n",
    ...AUDIENCES.map((a, i) => group(a, i === 0, byTopic(articles.filter((e) => e.audiences.includes(a)))
      .map((t, k) => menuSection(t.topic, t.articles.map((e) => link(e.id, e.title)), k === 0)))),
    group("reference", false, [menuSection("Questions and answers", [link(FAQ_SECTION, "All questions"), ...faqs.map((e) => link(e.id, e.title))], true)]),
  ].join("\n");

  const content = [
    INTRO,
    ...AUDIENCES.map((a) => `<div class="part" role="region" aria-label="${PART[a].title}">
<p class="part-title" aria-hidden="true">${PART[a].title}</p>
${byTopic(articles.filter((e) => partOf(e) === a)).flatMap((t) => t.articles).map((e) => articleSection(e, titles)).join("\n")}</div>
`),
    faqSection(faqs, titles),
  ].join("\n");

  return template.replace("{{NOTICE}}", () => notice).replace("{{MENU}}", () => menu).replace("{{CONTENT}}", () => content);
}

export const readTemplate = (): string =>
  readFileSync(join(import.meta.dirname, "manual-template.html"), "utf8").replaceAll("\r\n", "\n");
