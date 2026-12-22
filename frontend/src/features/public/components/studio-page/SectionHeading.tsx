import type { ReactNode } from "react";
import type { LucideIcon } from "lucide-react";

/** The heading every section of a public studio page starts with. */
export function SectionHeading({ id, icon: Icon, children }: { id: string; icon: LucideIcon; children: ReactNode }) {
  return (
    <h2 id={id} className="mb-4 flex items-center gap-2 text-lg font-semibold">
      <Icon className="h-5 w-5 shrink-0 text-muted-foreground/70" aria-hidden="true" />
      {children}
    </h2>
  );
}
