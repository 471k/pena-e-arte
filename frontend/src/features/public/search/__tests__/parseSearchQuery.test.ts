import { describe, expect, it } from "vitest";
import {
  joinSearchText,
  parseSearchQuery,
  partsFromParams,
  searchTitle,
  type SearchParts,
} from "../parseSearchQuery";
import { foldWord } from "../searchVocabulary";

/** The three parts only: what Discover searches with. */
function parts(text: string): SearchParts {
  const { style, city, rest } = parseSearchQuery(text);
  return { style, city, rest };
}

describe("parseSearchQuery (REDESIGN-INK P2.1)", () => {
  it.each<[string, SearchParts]>([
    // English
    ["blackwork near Durrës", { style: "blackwork", city: "Durrës", rest: "" }],
    ["Japanese sleeve artist", { style: "japanese", city: null, rest: "sleeve" }],
    ["fineline in Tirana", { style: "fineline", city: "Tirana", rest: "" }],
    ["fine line tattoo", { style: "fineline", city: null, rest: "" }],
    ["old school studios around Vlora", { style: "traditional", city: "Vlorë", rest: "" }],
    ["neo traditional rose", { style: "neo-traditional", city: null, rest: "rose" }],
    ["Neo-Traditional", { style: "neo-traditional", city: null, rest: "" }],
    ["watercolour bird", { style: "watercolor", city: null, rest: "bird" }],
    ["realistic portrait at Korça", { style: "realism", city: "Korçë", rest: "portrait" }],
    ["geometric", { style: "geometric", city: null, rest: "" }],
    ["irezumi", { style: "japanese", city: null, rest: "" }],
    // Albanian
    ["tatuazh japonez në Elbasan", { style: "japanese", city: "Elbasan", rest: "" }],
    ["realizëm afër Shkodrës", { style: "realism", city: "Shkodër", rest: "" }],
    ["linjë e hollë pranë Durrësit", { style: "fineline", city: "Durrës", rest: "" }],
    ["akuarel te Saranda", { style: "watercolor", city: "Sarandë", rest: "" }],
    ["gjeometrik rreth Fierit", { style: "geometric", city: "Fier", rest: "" }],
    ["tradicional Prishtinë", { style: "traditional", city: "Prishtinë", rest: "" }],
    ["artiste në Laç", { style: null, city: "Laç", rest: "" }],
    // No diacritics, other case
    ["REALIZEM NE DURRES", { style: "realism", city: "Durrës", rest: "" }],
    ["japoneze korce", { style: "japanese", city: "Korçë", rest: "" }],
    ["Blackwork GJIROKASTRA", { style: "blackwork", city: "Gjirokastër", rest: "" }],
    // The city first, or alone
    ["Tiranë blackwork", { style: "blackwork", city: "Tirana", rest: "" }],
    ["Kamza", { style: null, city: "Kamëz", rest: "" }],
    // Two styles: the first wins, the second stays a word
    ["blackwork realism", { style: "blackwork", city: null, rest: "realism" }],
    // Two cities: the first wins
    ["Durrës Vlorë", { style: null, city: "Durrës", rest: "Vlorë" }],
    // A name, kept as typed
    ["Ana Hoxha", { style: null, city: null, rest: "Ana Hoxha" }],
    ["sleeve by Ana", { style: null, city: null, rest: "sleeve by Ana" }],
  ])("%s", (text, expected) => {
    expect(parts(text)).toEqual(expected);
  });

  it("matches a city only as a whole word, never inside a name", () => {
    expect(parts("Fierina Ink")).toEqual({ style: null, city: null, rest: "Fierina Ink" });
    expect(parts("Laçaj")).toEqual({ style: null, city: null, rest: "Laçaj" });
  });

  it("reads an empty or blank text as nothing", () => {
    expect(parseSearchQuery("")).toEqual({ style: null, city: null, rest: "", tokens: [] });
    expect(parts("   ")).toEqual({ style: null, city: null, rest: "" });
  });

  it("drops every connector and filler word, in both languages", () => {
    expect(parts("tattoo tattoos artist artists studio studios near in at around")).toEqual({ style: null, city: null, rest: "" });
    expect(parts("tatuazh tatuazhe artiste studioja në ne afër afer pranë prane rreth te tek")).toEqual({ style: null, city: null, rest: "" });
  });

  it("keeps a city's trailing punctuation out of the match", () => {
    expect(parts("blackwork, Durrës.")).toEqual({ style: "blackwork", city: "Durrës", rest: "" });
  });

  it("reads 200 characters without trouble", () => {
    const long = `${"word ".repeat(38)}blackwork Durrës`.slice(0, 200);
    const parsed = parseSearchQuery(long);
    expect(long.length).toBeLessThanOrEqual(200);
    expect(parsed.style).toBe("blackwork");
    expect(parsed.rest.split(" ")).toHaveLength(38);
  });

  it("keeps the typed text on every token, and the matched value on styles and cities", () => {
    expect(parseSearchQuery("Old School në Tiranë sleeve").tokens).toEqual([
      { kind: "style", text: "Old School", value: "traditional" },
      { kind: "filler", text: "në" },
      { kind: "city", text: "Tiranë", value: "Tirana" },
      { kind: "word", text: "sleeve" },
    ]);
  });
});

describe("foldWord", () => {
  it("lowers, drops accents and trims punctuation", () => {
    expect(foldWord("Korçë,")).toBe("korce");
    expect(foldWord("(Durrës)")).toBe("durres");
  });
});

describe("joinSearchText / searchTitle / partsFromParams", () => {
  it("writes parts back as text the parser reads the same way", () => {
    const original: SearchParts = { style: "neo-traditional", city: "Durrës", rest: "rose" };
    expect(joinSearchText(original)).toBe("Neo-Traditional rose in Durrës");
    expect(parts(joinSearchText(original))).toEqual(original);
    expect(joinSearchText({ style: null, city: "Elbasan", rest: "" })).toBe("Elbasan");
    expect(joinSearchText({ style: null, city: null, rest: "" })).toBe("");
  });

  it("names a search the way the page title reads it", () => {
    expect(searchTitle({ style: "blackwork", city: "Durrës", rest: "" })).toBe("Blackwork in Durrës");
    expect(searchTitle({ style: "japanese", city: null, rest: "" })).toBe("Japanese");
    expect(searchTitle({ style: null, city: "Elbasan", rest: "" })).toBe("Studios in Elbasan");
    expect(searchTitle({ style: "japanese", city: null, rest: "sleeve" })).toBe("Japanese: \u201csleeve\u201d");
    expect(searchTitle({ style: null, city: null, rest: "Ana" })).toBe("Results for \u201cAna\u201d");
    expect(searchTitle({ style: null, city: null, rest: "" })).toBe("");
  });

  it("reads an old link's style or city out of ?q=", () => {
    expect(partsFromParams(new URLSearchParams("q=fineline&where=Tirana"))).toEqual({ style: "fineline", city: "Tirana", rest: "" });
    expect(partsFromParams(new URLSearchParams("q=blackwork+Durr%C3%ABs"))).toEqual({ style: "blackwork", city: "Durrës", rest: "" });
    expect(partsFromParams(new URLSearchParams("q=Ana"))).toEqual({ style: null, city: null, rest: "Ana" });
  });

  it("keeps the URL's own style and city, and an unknown city, as they are", () => {
    expect(partsFromParams(new URLSearchParams("style=realism&q=blackwork&where=Berlin")))
      .toEqual({ style: "realism", city: "Berlin", rest: "blackwork" });
    expect(partsFromParams(new URLSearchParams("style=nonsense"))).toEqual({ style: null, city: null, rest: "" });
    expect(partsFromParams(new URLSearchParams(""))).toEqual({ style: null, city: null, rest: "" });
  });
});
