import { describe, it, expect } from "vitest";
import { matchRoutes } from "react-router-dom";
import { routes } from "@/app/router";
import { AUDIENCES, loadKb, type KbEntry } from "../kb/kb.ts";
import { linksIn } from "../kb/validate.ts";
import { generate, staleFiles } from "../kb/export-manual.ts";
import { escapeHtml, manualFile, MANUAL_PATH, partOf } from "../kb/manual.ts";
// Every address the hand-written manual had before 24 Dec 2026. People have them in emails, bookmarks and messages.
import oldIds from "./oldManualIds.json";

const { entries } = loadKb();
const published = entries.filter((e) => e.status === "published");
const manual = manualFile(entries, "notice");
const page = new DOMParser().parseFromString(manual, "text/html");
const count = (id: string): number => page.querySelectorAll(`[id="${id}"]`).length;

const text = (value: string) => [{ kind: "text" as const, text: value }];
const entry = (over: Partial<KbEntry>): KbEntry => ({
  id: "one", type: "article", title: "One", topic: "Designs", audiences: ["client"], keywords: [], manualIds: [], status: "published",
  suggested: false, targets: [], summary: text("Short."), steps: [text("First.")], answer: [], ...over,
});

describe("the generated manual", () => {
  it("has every published article and question exactly once, and nothing twice", () => {
    for (const e of published) expect(count(e.id), e.id).toBe(1);
    const all = [...page.querySelectorAll("[id]")].map((n) => n.id);
    expect(all.filter((id, i) => all.indexOf(id) !== i)).toEqual([]);
  });

  it("still has every address of the old manual, inside a section a reader sees", () => {
    expect(oldIds.length).toBe(155);
    for (const id of oldIds) {
      expect(count(id), `#${id}`).toBe(1);
      expect(page.getElementById(id)?.closest("section[id]"), `#${id}`).not.toBeNull();
    }
  });

  it("prints an article in the part of its first audience and lists it in the menu of each", () => {
    for (const e of published.filter((a) => a.type === "article")) {
      expect(page.getElementById(e.id)?.getAttribute("data-role"), e.id).toBe(partOf(e));
      const menus = [...page.querySelectorAll(`a[data-nav-link][href="#${e.id}"]`)]
        .map((a) => a.closest(".role-nav-group")?.getAttribute("data-role"));
      expect(menus, e.id).toEqual(AUDIENCES.filter((a) => e.audiences.includes(a)));
    }
    const parts = [...page.querySelectorAll(".part")].map((p) => p.querySelector("section")?.getAttribute("data-role"));
    expect(parts).toEqual([...AUDIENCES]);
  });

  it("every link inside the manual lands", () => {
    const targets = new Set([...page.querySelectorAll('a[href^="#"]')].map((a) => a.getAttribute("href")!.slice(1)));
    expect(targets.size).toBeGreaterThan(100);
    for (const id of targets) expect(count(id), `#${id}`).toBe(1);
  });

  it("every other link goes to a real page of the app or to https", () => {
    const links = published.flatMap((e) => linksIn(e).map((href) => ({ id: e.id, href })));
    expect(links.length).toBeGreaterThan(0);
    for (const { id, href } of links.filter((l) => !l.href.startsWith("https://") && !l.href.startsWith(MANUAL_PATH))) {
      expect(matchRoutes(routes, href.split(/[?#]/)[0]!)?.at(-1)?.route.path, `${id}: ${href}`).not.toBe("*");
    }
  });

  it("escapes text, and keeps an address away from Cloudflare's rewriting", () => {
    expect(escapeHtml('<img src=x> & "it"')).toBe("&lt;img src=x&gt; &amp; &quot;it&quot;");
    expect(escapeHtml("Write to hello@example.com.")).toBe("Write to <!--email_off-->hello@example.com<!--/email_off-->.");
    const html = manualFile([entry({ title: "<b>", summary: text("{{MENU}} $& <script>"), steps: [[{ kind: "bold", text: "<i>" }]] })], "notice");
    expect(html).toContain("&lt;b&gt;</h2>");
    expect(html).toContain("<p>{{MENU}} $&amp; &lt;script&gt;</p>");
    expect(html).toContain('<span class="step-title">&lt;i&gt;</span>');
  });

  it("leaves a draft out, says who else an article is for, and offers no link to a page that needs an id", () => {
    const html = manualFile([
      entry({ id: "both", audiences: ["owner", "artist", "admin"], route: "/pay/:paymentId" }),
      entry({ id: "a-draft", status: "draft" }),
      entry({ id: "open", route: "/book" }),
    ], "notice");
    expect(html).toContain('<section id="both" data-role="artist">');
    expect(html).toContain("Also for studio owners and the TattooOS team.");
    expect(html).not.toContain("a-draft");
    expect(html).not.toContain("/pay/");
    expect(html).toContain('<a href="/book">Open this page</a>');
  });
});

describe("export-manual --check", () => {
  it("finds a file that was edited by hand, or that is missing", () => {
    const files = generate();
    expect(staleFiles((path) => files.get(path) ?? null)).toEqual([]);
    expect(staleFiles((path) => (path.endsWith("index.html") ? `${files.get(path)} ` : files.get(path)!))).toEqual([`public${MANUAL_PATH}`]);
    expect(staleFiles(() => null)).toHaveLength(files.size);
  });
});
