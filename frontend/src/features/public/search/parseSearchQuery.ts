// The one search field's reader (REDESIGN-INK P2.1): pure, no network. "blackwork near Durrës" is the style
// Blackwork, the city Durrës and no other words; "Japanese sleeve artist" is Japanese and the word "sleeve".

import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { CITY_VOCABULARY, FILLER_WORDS, STYLE_VOCABULARY, foldWord, type VocabularyEntry } from "./searchVocabulary";

export type ParsedTokenKind = "style" | "city" | "filler" | "word";

export interface ParsedToken {
  kind: ParsedTokenKind;
  /** The text as typed (several words for a phrase such as "old school"). */
  text: string;
  /** The style's value or the city's display name; absent for filler and plain words. */
  value?: string;
}

export interface ParsedSearch {
  /** A TATTOO_STYLE_OPTIONS value, or null. */
  style: string | null;
  /** The city's display name (what Discover's ?where= takes), or null. */
  city: string | null;
  /** Everything else, as typed, filler words dropped: an artist's name, "sleeve". */
  rest: string;
  tokens: ParsedToken[];
}

/** The three parts a search is made of; what the URL keeps as ?style=, ?where= and ?q=. */
export type SearchParts = Pick<ParsedSearch, "style" | "city" | "rest">;

export const EMPTY_PARTS: SearchParts = { style: null, city: null, rest: "" };

interface Match {
  entry: VocabularyEntry;
  length: number;
}

/** The longest phrase of `vocabulary` that starts at `words[at]`, if any. */
function longestMatch(words: readonly string[], at: number, vocabulary: ReadonlyArray<VocabularyEntry>): Match | null {
  let best: Match | null = null;
  for (const entry of vocabulary) {
    for (const p of entry.phrases) {
      if (p.length === 0 || at + p.length > words.length) continue;
      if (best !== null && p.length <= best.length) continue;
      if (p.every((word, i) => words[at + i] === word)) best = { entry, length: p.length };
    }
  }
  return best;
}

export function parseSearchQuery(text: string): ParsedSearch {
  const typed: string[] = text.trim().split(/\s+/).filter((w) => w !== "");
  const folded: string[] = typed.map(foldWord);
  const tokens: ParsedToken[] = [];
  let style: string | null = null;
  let city: string | null = null;

  let i = 0;
  while (i < typed.length) {
    // The first style and the first city are read; a second one stays a plain word (it may be part of a name).
    const styleMatch: Match | null = style === null ? longestMatch(folded, i, STYLE_VOCABULARY) : null;
    const cityMatch: Match | null = city === null ? longestMatch(folded, i, CITY_VOCABULARY) : null;
    const match: Match | null = styleMatch && (!cityMatch || styleMatch.length >= cityMatch.length) ? styleMatch : cityMatch;
    if (match !== null) {
      const kind: ParsedTokenKind = match === styleMatch ? "style" : "city";
      if (kind === "style") style = match.entry.value;
      else city = match.entry.value;
      tokens.push({ kind, text: typed.slice(i, i + match.length).join(" "), value: match.entry.value });
      i += match.length;
      continue;
    }
    const kind: ParsedTokenKind = folded[i] === "" ? "word" : FILLER_WORDS.has(folded[i]) ? "filler" : "word";
    tokens.push({ kind, text: typed[i] });
    i += 1;
  }

  const rest: string = tokens.filter((t) => t.kind === "word").map((t) => t.text).join(" ");
  return { style, city, rest, tokens };
}

/** A style's label ("neo-traditional" → "Neo-Traditional"); the value itself if it isn't a known style. */
export function styleLabel(value: string): string {
  return TATTOO_STYLE_OPTIONS.find((option) => option.value === value)?.label ?? value;
}

/** True when the search has at least one part. */
export function hasParts(parts: SearchParts): boolean {
  return parts.style !== null || parts.city !== null || parts.rest.trim() !== "";
}

/** The parts written back as text the parser reads the same way: "Blackwork sleeve in Durrës". */
export function joinSearchText(parts: SearchParts): string {
  const what: string = [parts.style ? styleLabel(parts.style) : "", parts.rest.trim()].filter((s) => s !== "").join(" ");
  if (!parts.city) return what;
  return what ? `${what} in ${parts.city}` : parts.city;
}

/** A search's name, for Discover's h1 and the full-search suggestion: "Blackwork in Durrës", "Studios in Elbasan". */
export function searchTitle(parts: SearchParts): string {
  const label: string | null = parts.style ? styleLabel(parts.style) : null;
  const rest: string = parts.rest.trim();
  const base: string = label && parts.city ? `${label} in ${parts.city}` : label ? label : parts.city ? `Studios in ${parts.city}` : "";
  if (!rest) return base;
  return base ? `${base}: \u201c${rest}\u201d` : `Results for \u201c${rest}\u201d`;
}

/**
 * The parts Discover's address holds. A style or a city typed into ?q= by an older link ("?q=fineline&where=Tirana")
 * moves to its own part, so the old link reads the way the field reads the same words today.
 */
export function partsFromParams(params: URLSearchParams): SearchParts {
  const styleParam: string = (params.get("style") ?? "").trim();
  const where: string = (params.get("where") ?? "").trim();
  const q: string = (params.get("q") ?? "").trim();
  const knownStyle: string | null = TATTOO_STYLE_OPTIONS.some((o) => o.value === styleParam) ? styleParam : null;
  if (!q) return { style: knownStyle, city: where || null, rest: "" };
  const fromQ: ParsedSearch = parseSearchQuery(q);
  return {
    style: knownStyle ?? fromQ.style,
    city: where || fromQ.city,
    // A style or city that a part already holds stays among the words, as typed.
    rest: fromQ.tokens
      .filter((t) => t.kind === "word"
        || (t.kind === "style" && knownStyle !== null)
        || (t.kind === "city" && where !== ""))
      .map((t) => t.text)
      .join(" "),
  };
}
