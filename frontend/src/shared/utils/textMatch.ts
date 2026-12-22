const plain = (text: string): string => text.normalize("NFD").replace(/\p{M}/gu, "").toLowerCase();

/** Case and accents don't count: "koci" finds "Koçi". */
export const fold = (text: string): string => plain(text).trim();

export interface TextPart { text: string; match: boolean }

/** The text in parts, those that match the term marked, so a search result can show why it was found. */
export function splitMatches(text: string, term: string): TextPart[] {
  const wanted = fold(term);
  if (!wanted) return [{ text, match: false }];

  // The plain text, and for each of its letters the place in the original: an accent can be a character of its own.
  let folded = "";
  const from: number[] = [];
  let at = 0;
  for (const letter of text) {
    const letters = plain(letter);
    for (let i = 0; i < letters.length; i++) from.push(at);
    folded += letters;
    at += letter.length;
  }
  from.push(text.length);

  const parts: TextPart[] = [];
  let done = 0;
  for (let i = folded.indexOf(wanted); i >= 0; i = folded.indexOf(wanted, i + wanted.length)) {
    const [start, end] = [from[i], from[i + wanted.length]];
    if (start > done) parts.push({ text: text.slice(done, start), match: false });
    parts.push({ text: text.slice(start, end), match: true });
    done = end;
  }
  if (done < text.length) parts.push({ text: text.slice(done), match: false });
  return parts;
}
