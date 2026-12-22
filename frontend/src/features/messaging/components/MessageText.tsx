import { splitLinks } from "../messageLinks";

/** A message's words, with its web addresses as links. React nodes only: the text is never read as HTML. */
export function MessageText({ text }: { text: string }) {
  return splitLinks(text).map((part, i) => (part.href === undefined ? part.text : (
    <a key={i} href={part.href} target="_blank" rel="noopener noreferrer" className="underline underline-offset-2">
      {part.text}
      <span className="sr-only"> (opens in a new tab)</span>
    </a>
  )));
}
