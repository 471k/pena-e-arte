import { describe, it, expect } from "vitest";
// `?raw` returns the file's text without Node's `fs` (not in tsconfig.app.json `types`).
// Same pattern as planNamesInDocs.test.ts.
import userManualHtml from "../../../../public/user-manual/index.html?raw";

// Why this exists: Cloudflare's Email Address Obfuscation rewrites anything address-shaped
// in served HTML into a /cdn-cgi/l/email-protection link plus an injected decode script.
// Inside an SVG <text> element (the manual's illustration mockups) that breaks the label.
// Every sample address must sit inside <!--email_off--> ... <!--/email_off-->, which
// Cloudflare documents as the per-span opt-out, so the zone-wide protection can stay on.
// See architecture.md Decisions Log, "Manual sample addresses wrapped against Cloudflare
// email obfuscation".
const EMAIL_OFF_SPAN: RegExp = /<!--email_off-->.*?<!--\/email_off-->/gs;
const EMAIL_ADDRESS: RegExp = /[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}/;

describe("standalone user manual email obfuscation guard", () => {
  it("every address in the standalone manual is wrapped against Cloudflare obfuscation", () => {
    const outsideWrappedSpans: string = userManualHtml.replace(EMAIL_OFF_SPAN, "");
    expect(outsideWrappedSpans.match(EMAIL_ADDRESS)?.[0]).toBeUndefined();
  });

  it("keeps at least one email_off marker, so the check above cannot pass vacuously", () => {
    expect(userManualHtml).toContain("<!--email_off-->");
  });
});
