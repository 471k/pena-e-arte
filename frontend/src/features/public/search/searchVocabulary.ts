// The words the one search field understands (REDESIGN-INK P2, D8: Albanian words before the app is translated).
// Written the way people type them; matching folds case and accents (see foldWord), so "Durres" finds "Durrës" and
// "JAPONEZ" finds Japanese. Engineering's draft: every Albanian form below is on Marketing's copy sheet (D9).

import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";

/** Lower case, accents dropped ("ë" → "e", "ç" → "c"), punctuation trimmed from both ends. Matching only. */
export function foldWord(word: string): string {
  return word
    .toLowerCase()
    .normalize("NFD")
    .replace(/\p{M}/gu, "")
    .replace(/^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu, "");
}

/** A phrase as the folded words it is matched by ("Linjë e hollë" → ["linje", "e", "holle"]). */
function phrase(text: string): readonly string[] {
  return text.split(/\s+/).map(foldWord).filter((w) => w !== "");
}

export interface VocabularyEntry {
  /** What a match stands for: a TATTOO_STYLE_OPTIONS value, or a city's display name. */
  readonly value: string;
  readonly phrases: ReadonlyArray<readonly string[]>;
}

const STYLE_FORMS: Readonly<Record<string, readonly string[]>> = {
  blackwork: ["blackwork", "black work", "black-work", "blackworks"],
  realism: ["realism", "realistic", "realist", "realizëm", "realizmi", "realiste", "realistik", "realistike"],
  traditional: ["traditional", "old school", "old-school", "oldschool", "tradicional", "tradicionale", "tradicionali"],
  geometric: ["geometric", "geometrical", "geometry", "geometrik", "geometrike", "gjeometrik", "gjeometrike", "gjeometri"],
  fineline: ["fineline", "finelines", "fine line", "fine lines", "fine-line", "linjë e hollë", "linja të holla", "vija të holla"],
  watercolor: ["watercolor", "watercolors", "watercolour", "watercolours", "water color", "water colour", "akuarel", "akuarele", "akuarelë"],
  "neo-traditional": ["neo-traditional", "neo traditional", "neotraditional", "neo trad", "neo-trad", "neotrad", "neo-tradicional", "neo tradicional", "neotradicional"],
  japanese: ["japanese", "japonez", "japoneze", "japonezë", "irezumi", "japan", "japoni"],
};

/** Every style, with its label and the forms it is typed in. Mirrors TATTOO_STYLE_OPTIONS (no style of its own). */
export const STYLE_VOCABULARY: ReadonlyArray<VocabularyEntry> = TATTOO_STYLE_OPTIONS.map((option) => ({
  value: option.value,
  phrases: [option.label, option.value, ...(STYLE_FORMS[option.value] ?? [])].map(phrase),
}));

/**
 * Albanian towns, and Prishtina. The first form is the display name Discover's "Where" has always taken (the
 * English spelling: "Tirana", the rest as in Albanian); then the indefinite, definite and "of/near" (ablative)
 * forms, so "pranë Durrësit" finds Durrës.
 */
const CITY_FORMS: ReadonlyArray<readonly string[]> = [
  ["Tirana", "Tiranë", "Tiranës"],
  ["Durrës", "Durrësi", "Durrësit"],
  ["Vlorë", "Vlora", "Vlorës"],
  ["Shkodër", "Shkodra", "Shkodrës"],
  ["Elbasan", "Elbasani", "Elbasanit"],
  ["Korçë", "Korça", "Korçës"],
  ["Fier", "Fieri", "Fierit"],
  ["Berat", "Berati", "Beratit"],
  ["Lushnjë", "Lushnja", "Lushnjës"],
  ["Kavajë", "Kavaja", "Kavajës"],
  ["Pogradec", "Pogradeci", "Pogradecit"],
  ["Gjirokastër", "Gjirokastra", "Gjirokastrës"],
  ["Sarandë", "Saranda", "Sarandës"],
  ["Lezhë", "Lezha", "Lezhës"],
  ["Kukës", "Kuksi", "Kukësi", "Kuksit"],
  ["Kamëz", "Kamza", "Kamzës"],
  ["Krujë", "Kruja", "Krujës"],
  ["Laç", "Laçi", "Laçit"],
  ["Peshkopi", "Peshkopia", "Peshkopisë"],
  ["Kuçovë", "Kuçova", "Kuçovës"],
  ["Ksamil", "Ksamili", "Ksamilit"],
  ["Prishtinë", "Prishtina", "Prishtinës"],
];

export const CITY_VOCABULARY: ReadonlyArray<VocabularyEntry> = CITY_FORMS.map((forms) => ({
  value: forms[0],
  phrases: forms.map(phrase),
}));

/** Connector and filler words: read, then dropped from the words searched for (folded forms). */
export const FILLER_WORDS: ReadonlySet<string> = new Set(
  [
    "near", "in", "at", "around", "artist", "artists", "studio", "studios", "tattoo", "tattoos",
    "në", "afër", "pranë", "rreth", "te", "tek", "tatuazh", "tatuazhe", "artiste", "studioja",
  ].map(foldWord),
);
