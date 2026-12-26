// Shared facts for the four legal documents. One place to change a version, date or contact.
// Version 1: signed off by the reviewing lawyer on 2026-11-25 (record: claude-shared/legal/lawyer-pack-platform-terms-filled-2026-11-25.md).
// Version 2 (RUN16): counsel's signed changes to the Terms, Refund Policy, Privacy Notice and pricing, signed by Artan Treska
// per Phi on 16 Dec 2026 (record: claude-shared/legal/lawyer-pack-terms-update-2026-12-16-signed.md). "Last updated" is the
// publication date (counsel 2.1 (b)), the day this version was merged, in Paris.

/** Every published version and the day it was published, oldest first. The last one is the version in force. */
export const LEGAL_VERSION_HISTORY: ReadonlyArray<{ version: string; lastUpdated: string }> = [
  { version: "1", lastUpdated: "25 November 2026" },
  { version: "2", lastUpdated: "16 December 2026" },
];

export const LEGAL_VERSION = "2";
export const LEGAL_LAST_UPDATED = "16 December 2026";
/** The Privacy Policy's own date, "5 January 2027" for example. Setting it publishes the five lines about support requests
 *  (SUPPORT-REQUEST-POLICY), so it is set on the day that the notice names and not before. Null until then: the page shows
 *  LEGAL_LAST_UPDATED like the other three. The two Meta texts come with the pixel, that day or later, and never before it
 *  (META-PIXEL; metaPixelSwitch.test.ts). The Terms keep their date (Legal, 24 Dec 2026). */
export const PRIVACY_LAST_UPDATED: string | null = null;
export const LEGAL_CONTACT_EMAIL = "support@tattooos.co";
