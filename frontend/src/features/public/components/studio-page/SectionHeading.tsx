import type { ReactNode } from "react";

/** The heading every section of a studio's or an artist's page starts with. */
export function SectionHeading({ id, children }: { id: string; children: ReactNode }) {
  return <h2 id={id} className="text-2xl leading-tight font-semibold tracking-[-0.01em] [overflow-wrap:anywhere]">{children}</h2>;
}
