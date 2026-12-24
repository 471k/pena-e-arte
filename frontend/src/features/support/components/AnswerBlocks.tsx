import { Fragment, type ReactElement } from "react";
import { pagePattern } from "@/app/pagePattern";
import type { AnswerBlock, AnswerSpan } from "../support.types";

const LINK = "text-link underline underline-offset-2 hover:no-underline rounded-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

interface AnswerBlocksProps {
  blocks: AnswerBlock[];
  onOpenPage: (path: string) => void;
}

/**
 * The one place where an answer becomes elements. It arrives as blocks of plain text with bold words and links, never as
 * HTML or Markdown, so whatever a model wrote is shown as the characters it is. The server has checked the links against
 * the articles; here a link stays one only when it is https or a page of the app.
 */
export function AnswerBlocks({ blocks, onOpenPage }: AnswerBlocksProps): ReactElement {
  const lineOf = (spans: AnswerSpan[]) => spans.map((span, i) => <Fragment key={i}><Span span={span} onOpenPage={onOpenPage} /></Fragment>);
  return (
    <div className="space-y-[8px] text-sm [overflow-wrap:anywhere]">
      {blocks.map((block, i) => {
        if (block.kind === "paragraph") return <p key={i}>{block.items.map(lineOf)}</p>;
        const List = block.kind === "steps" ? "ol" : "ul";
        return (
          <List key={i} className={`${block.kind === "steps" ? "list-decimal" : "list-disc"} space-y-[4px] pl-[20px]`}>
            {block.items.map((item, j) => <li key={j}>{lineOf(item)}</li>)}
          </List>
        );
      })}
    </div>
  );
}

function Span({ span, onOpenPage }: { span: AnswerSpan; onOpenPage: (path: string) => void }): ReactElement {
  const words = span.bold ? <strong>{span.text}</strong> : <>{span.text}</>;
  if (span.link === null) return words;
  if (isHttps(span.link)) {
    return <a href={span.link} target="_blank" rel="noopener noreferrer" className={LINK}>{words}</a>;
  }
  if (pagePattern(span.link) === null) return words;
  const path: string = span.link;
  return (
    <a href={path} className={LINK} onClick={(e) => { e.preventDefault(); onOpenPage(path); }}>{words}</a>
  );
}

function isHttps(link: string): boolean {
  try {
    return link.startsWith("https://") && new URL(link).protocol === "https:";
  } catch {
    return false;
  }
}
