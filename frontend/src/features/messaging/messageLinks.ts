export interface TextPart {
  text: string;
  /** Set for a web address: what to open. Always http or https. */
  href?: string;
}

const CLOSING = new Set([".", ",", ";", ":", "!", "?", "'", "\"", "»", "”", "’", "…", ")", "]", "}"]);
const OPENS: Record<string, string> = { ")": "(", "]": "[", "}": "{" };

const count = (text: string, char: string): number => text.split(char).length - 1;

/** Where the address ends once the sentence's own punctuation is left out: "(see https://a.co/b)." ends at "b". */
function addressEnd(match: string): number {
  let end = match.length;
  while (end > 0) {
    const last = match[end - 1];
    if (!CLOSING.has(last)) break;
    // A closing bracket belongs to the address when it closes one inside it: ".../Tattoo_(disambiguation)".
    const opener = OPENS[last];
    if (opener && count(match.slice(0, end), opener) >= count(match.slice(0, end), last)) break;
    end -= 1;
  }
  return end;
}

function isAddress(text: string): boolean {
  try {
    return ["http:", "https:"].includes(new URL(text).protocol);
  } catch {
    return false; // "https://" alone, or a host no address can have
  }
}

/**
 * A message's text split at its web addresses. Only `http://` and `https://` count: "javascript:", "data:", a bare
 * "tattooos.co" and an email address stay text (MESSAGES-PAGE, C5). The parts put together are the text, unchanged.
 */
export function splitLinks(text: string): TextPart[] {
  const parts: TextPart[] = [];
  let from = 0;
  for (const match of text.matchAll(/https?:\/\/[^\s<>"]+/gi)) {
    const address = match[0].slice(0, addressEnd(match[0]));
    if (!isAddress(address)) continue;
    if (match.index > from) parts.push({ text: text.slice(from, match.index) });
    parts.push({ text: address, href: address });
    from = match.index + address.length;
  }
  if (from < text.length) parts.push({ text: text.slice(from) });
  return parts;
}
