import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactElement, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";
import { X } from "lucide-react";
import { cn } from "@/shared/utils/cn";
import { useGetSearchSuggestionsQuery, type ArtistSuggestion } from "../publicApi";
import { hasParts, searchTitle, styleLabel, type SearchParts } from "./parseSearchQuery";
import {
  SEARCH_FIELD_LABEL,
  SEARCH_FIELD_PLACEHOLDER,
  SEARCH_FIELD_HINT,
  SEARCH_UNDERSTOOD_AS,
  SEARCH_SUGGESTIONS_LABEL,
  SEARCH_SUGGESTION_ARTISTS,
  SEARCH_SUGGESTION_STYLES_AND_CITIES,
  SEARCH_SUGGESTION_EVERY_CITY,
  SEARCH_SUGGESTION_EVERY_STYLE,
  searchSuggestionDetail,
  artistSuggestionDetail,
  chipKindLabel,
  removeChipLabel,
  type ChipKind,
} from "./searchCopy";

// REDESIGN-INK P2.2: the one search field of Home and Discover, an ARIA 1.2 combobox
// (https://www.w3.org/WAI/ARIA/apg/patterns/combobox/, "list autocomplete"): ↑/↓ move through the suggestions,
// Enter picks the active one (or lets the form submit the text when none is), Esc closes the list, Tab leaves.
// Under the field, the chips read back what the text was understood as; each removes its part.

/** Artist suggestions wait this long after the last keystroke (a timer side effect, not data fetching). */
export const SUGGESTION_DEBOUNCE_MS: number = 250;
/** The API's bounds for the words it searches (GetSearchSuggestionsValidator). */
const SUGGESTION_MIN: number = 2;
const SUGGESTION_MAX: number = 60;
const ARTISTS_SHOWN: number = 3;

type Option =
  | { kind: "search"; key: string; parts: SearchParts; label: string; detail: string }
  | { kind: "artist"; key: string; artist: ArtistSuggestion }
  | { kind: "style" | "city"; key: string; parts: SearchParts; label: string; detail: string };

export interface SearchFieldProps {
  /** The field's text, owned by the page. */
  text: string;
  onTextChange: (text: string) => void;
  /** What the text was understood as: what the chips read back and the suggestions are built from. */
  parts: SearchParts;
  /** A search to run: a picked suggestion (the full search, a style or a city alone). */
  onSearch: (parts: SearchParts) => void;
  /** A chip's ✕: the page removes that part from the text (and, on Discover, from the search). */
  onRemovePart: (kind: ChipKind) => void;
  /**
   * The wrapper around the label, the input and the decoration (Home: `ink-fields`, so the cartridge lines up with
   * its line). Never given a z-index here: Home's cartridge must stay in the hero's stacking order, under the h1.
   */
  fieldClassName?: string;
  /** On the chips and the hint (Home: above the cartridge). */
  aboveClassName?: string;
  inputClassName?: string;
  labelClassName?: string;
  /** Drawn inside the wrapper after the input: Home's search line and cartridge. */
  decoration?: ReactNode;
  /** The chips' and hint's surface: "ink" on the ink ground. */
  className?: string;
  /**
   * Where the suggestions list goes. "overlay" (default, Discover): it floats under the input and covers what's
   * below. "inline" (Home): it takes up room after the search line and pushes the rest down, so it never covers the
   * form's own button (REDESIGN-INK-RELAND: the 18 Dec P2 live check failed on exactly that).
   */
  listPlacement?: "overlay" | "inline";
}

export function SearchField({
  text, onTextChange, parts, onSearch, onRemovePart, fieldClassName, aboveClassName, inputClassName, labelClassName, decoration,
  className, listPlacement = "overlay",
}: SearchFieldProps): ReactElement {
  const navigate = useNavigate();
  const id: string = useId();
  const inputId: string = `${id}-input`;
  const listboxId: string = `${id}-list`;
  const hintId: string = `${id}-hint`;
  const chipsLabelId: string = `${id}-chips`;
  const inputRef = useRef<HTMLInputElement>(null);

  const [focused, setFocused] = useState<boolean>(false);
  const [dismissed, setDismissed] = useState<boolean>(false);
  const [activeIndex, setActiveIndex] = useState<number>(-1);

  // The words to look artists up by, debounced. Approved pattern: a timer, not a fetch (RTK Query fetches).
  const words: string = parts.rest.trim().slice(0, SUGGESTION_MAX).trim();
  const [debouncedWords, setDebouncedWords] = useState<string>(words);
  useEffect(() => {
    const timer: ReturnType<typeof setTimeout> = setTimeout(() => setDebouncedWords(words), SUGGESTION_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [words]);
  const lookUp: boolean = focused && debouncedWords.length >= SUGGESTION_MIN && debouncedWords === words;
  const { currentData } = useGetSearchSuggestionsQuery(debouncedWords, { skip: !lookUp });
  const artists: ArtistSuggestion[] = lookUp ? (currentData?.artists ?? []).slice(0, ARTISTS_SHOWN) : [];

  const options: Option[] = buildOptions(text, parts, artists);
  const open: boolean = focused && !dismissed && text.trim() !== "" && options.length > 0;
  const active: number = open && activeIndex < options.length ? activeIndex : -1;
  const optionId = (index: number): string => `${id}-opt-${index}`;

  function changeText(next: string): void {
    onTextChange(next);
    setDismissed(false);
    setActiveIndex(-1);
  }

  function pick(option: Option): void {
    setDismissed(true);
    setActiveIndex(-1);
    if (option.kind === "artist") {
      navigate(`/artist/${encodeURIComponent(option.artist.slug)}`);
      return;
    }
    onSearch(option.parts);
  }

  function handleKeyDown(event: KeyboardEvent<HTMLInputElement>): void {
    if (event.key === "ArrowDown" || event.key === "ArrowUp") {
      if (options.length === 0) return;
      event.preventDefault();
      setDismissed(false);
      const step: number = event.key === "ArrowDown" ? 1 : -1;
      setActiveIndex((current) => {
        const from: number = open ? current : -1;
        if (from === -1) return step === 1 ? 0 : options.length - 1;
        return (from + step + options.length) % options.length;
      });
      return;
    }
    if (event.key === "Enter" && active >= 0) {
      event.preventDefault();
      pick(options[active]);
      return;
    }
    if (event.key === "Escape" && open) {
      event.preventDefault();
      setDismissed(true);
      setActiveIndex(-1);
    }
  }

  function removePart(kind: ChipKind): void {
    onRemovePart(kind);
    // The chip's button is gone: focus goes back to the field, never to the page's top.
    inputRef.current?.focus();
  }

  const chips: Array<{ kind: ChipKind; value: string }> = [
    ...(parts.style ? [{ kind: "style" as const, value: styleLabel(parts.style) }] : []),
    ...(parts.city ? [{ kind: "city" as const, value: parts.city }] : []),
    ...(parts.rest.trim() ? [{ kind: "rest" as const, value: parts.rest.trim() }] : []),
  ];

  const artistStart: number = options.findIndex((o) => o.kind === "artist");
  const aloneStart: number = options.findIndex((o) => o.kind === "style" || o.kind === "city");

  function renderOption(option: Option, index: number): ReactElement {
    const isActive: boolean = index === active;
    const label: string = option.kind === "artist" ? option.artist.name : option.label;
    const detail: string = option.kind === "artist" ? artistSuggestionDetail(option.artist) : option.detail;
    return (
      <li
        key={option.key}
        id={optionId(index)}
        role="option"
        aria-selected={isActive}
        // Keeps the focus in the field: a click picks without blurring it first.
        onMouseDown={(event) => event.preventDefault()}
        onClick={() => pick(option)}
        onMouseMove={() => { if (activeIndex !== index) setActiveIndex(index); }}
        className={cn(
          "flex min-h-11 cursor-pointer flex-col justify-center gap-0.5 px-4 py-2.5",
          isActive && "bg-accent text-accent-foreground",
          // forced-colors: the active option keeps a visible mark without the background.
          isActive && "forced-colors:outline forced-colors:outline-2 forced-colors:-outline-offset-2",
        )}
      >
        <span className="text-base font-medium [overflow-wrap:anywhere]">{label}</span>
        <span className="text-sm text-muted-foreground [overflow-wrap:anywhere]">{detail}</span>
      </li>
    );
  }

  const inline: boolean = listPlacement === "inline";
  // One list, in one of two places; its ARIA wiring (aria-controls, aria-activedescendant, hidden) is the same in both.
  const list: ReactElement = (
    <ul
      id={listboxId}
      role="listbox"
      aria-label={SEARCH_SUGGESTIONS_LABEL}
      hidden={!open}
      data-testid="search-suggestions"
      className={cn(
        "overflow-y-auto rounded-md border border-border bg-popover py-1 text-popover-foreground shadow-lg",
        inline
          // In the flow after the search line: it pushes the chips, the hint and the form's button down. Shorter, so
          // the button stays near on a 390x844 phone; above Home's cartridge art the way the chips are.
          ? cn("relative mt-3 max-h-[min(20rem,45vh)] short-viewport:max-h-[50vh]", aboveClassName)
          : "absolute inset-x-0 top-full z-30 mt-2 max-h-[min(26rem,60vh)] short-viewport:max-h-[50vh]",
      )}
    >
      {options.map((option, index) => (
        <OptionWithHeading
          key={option.key}
          heading={index === artistStart ? SEARCH_SUGGESTION_ARTISTS : index === aloneStart ? SEARCH_SUGGESTION_STYLES_AND_CITIES : null}
        >
          {renderOption(option, index)}
        </OptionWithHeading>
      ))}
    </ul>
  );

  return (
    <div className={cn("min-w-0", className)}>
      <div className={fieldClassName}>
        <label htmlFor={inputId} className={labelClassName}>{SEARCH_FIELD_LABEL}</label>
        {/* The list hangs from this box, not from the wrapper (Home's wrapper is positioned only from 900px). */}
        <div className="relative">
        <input
          ref={inputRef}
          id={inputId}
          name="search"
          type="text"
          role="combobox"
          aria-expanded={open}
          aria-controls={listboxId}
          aria-autocomplete="list"
          aria-activedescendant={active >= 0 ? optionId(active) : undefined}
          aria-describedby={hintId}
          autoComplete="off"
          spellCheck={false}
          enterKeyHint="search"
          size={1}
          maxLength={200}
          placeholder={SEARCH_FIELD_PLACEHOLDER}
          value={text}
          onChange={(event) => changeText(event.target.value)}
          onKeyDown={handleKeyDown}
          onFocus={() => setFocused(true)}
          onBlur={() => { setFocused(false); setActiveIndex(-1); }}
          className={inputClassName}
        />
        {!inline && list}
        </div>
        {decoration}
      </div>
      {inline && list}

      {chips.length > 0 && (
        <div className={cn("mt-3 flex flex-wrap items-center gap-x-3 gap-y-2", aboveClassName)} data-testid="search-chips">
          <p id={chipsLabelId} className="text-sm text-muted-foreground">{SEARCH_UNDERSTOOD_AS}</p>
          <ul aria-labelledby={chipsLabelId} className="flex min-w-0 flex-wrap gap-2">
            {chips.map((chip) => (
              <li key={chip.kind} className="min-w-0">
                <button
                  type="button"
                  aria-label={removeChipLabel(chip.kind, chip.value)}
                  onClick={() => removePart(chip.kind)}
                  className="inline-flex min-h-11 max-w-full items-center gap-2 rounded-full border border-border bg-secondary py-1 pr-3 pl-4
                             text-left text-sm text-secondary-foreground hover:bg-accent
                             focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                >
                  {/* The space between the two spans is part of the visible text ("Style Blackwork"), so the button's
                      name, "Remove style: Blackwork", contains what it shows (WCAG 2.5.3, Label in Name). */}
                  <span className="text-muted-foreground">{chipKindLabel(chip.kind)}</span>{" "}
                  <span className="min-w-0 font-semibold [overflow-wrap:anywhere]">{chip.value}</span>
                  <X className="h-4 w-4 shrink-0" aria-hidden="true" />
                </button>
              </li>
            ))}
          </ul>
        </div>
      )}
      <p id={hintId} className={cn("mt-3 text-sm text-muted-foreground", aboveClassName)}>{SEARCH_FIELD_HINT}</p>
    </div>
  );
}

/**
 * A group's visible heading goes before its first option, outside the option's name (presentation, hidden from
 * assistive tech: an option's own text says what it is, "Every city" and the artist's styles).
 */
function OptionWithHeading({ heading, children }: { heading: string | null; children: ReactNode }): ReactElement {
  if (heading === null) return <>{children}</>;
  return (
    <>
      <li role="presentation" aria-hidden="true" className="px-4 pt-3 pb-1 text-xs font-medium uppercase tracking-[0.12em] text-muted-foreground">
        {heading}
      </li>
      {children}
    </>
  );
}

/** The suggestions, in order (P2.3): the full search; up to 3 artists; the style alone; the city alone. */
function buildOptions(text: string, parts: SearchParts, artists: ArtistSuggestion[]): Option[] {
  const options: Option[] = [];
  if (text.trim() === "") return options;
  if (hasParts(parts)) {
    options.push({ kind: "search", key: "search", parts, label: searchTitle(parts), detail: searchSuggestionDetail(parts) });
  }
  for (const artist of artists) options.push({ kind: "artist", key: `artist-${artist.slug}`, artist });
  const several: boolean = [parts.style !== null, parts.city !== null, parts.rest.trim() !== ""].filter(Boolean).length > 1;
  if (several && parts.style) {
    const alone: SearchParts = { style: parts.style, city: null, rest: "" };
    options.push({ kind: "style", key: "style", parts: alone, label: styleLabel(parts.style), detail: SEARCH_SUGGESTION_EVERY_CITY });
  }
  if (several && parts.city) {
    const alone: SearchParts = { style: null, city: parts.city, rest: "" };
    options.push({ kind: "city", key: "city", parts: alone, label: parts.city, detail: SEARCH_SUGGESTION_EVERY_STYLE });
  }
  return options;
}
