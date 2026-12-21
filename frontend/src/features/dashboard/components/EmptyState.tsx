import type { ReactNode } from "react";
import type { LucideIcon } from "lucide-react";
import { cn } from "@/shared/utils/cn";

/**
 * The owner's home has one empty-state pattern (OWNER-DASHBOARD 2.5): an icon in a circle, a bold line, a muted line
 * and optional actions, left-aligned in a dashed 1px `--color-rule` box. Used by "Today by artist" and "Needs you".
 * It never holds the page's primary button: that stays in the header (one primary per page).
 */
export function EmptyState({
  icon: Icon, title, description, actions, className, testId,
}: {
  icon: LucideIcon;
  title: string;
  description: string;
  actions?: ReactNode;
  className?: string;
  testId?: string;
}) {
  return (
    <div
      // Icon beside the text from sm up; above it on a phone, where at 200% text the icon and padding left ~100px.
      className={cn("flex flex-col items-start gap-3 rounded-lg border border-dashed border-rule p-5 sm:flex-row sm:gap-4", className)}
      data-testid={testId}
      data-empty-state=""
    >
      <span
        aria-hidden="true"
        className="flex size-10 shrink-0 items-center justify-center rounded-full bg-muted text-muted-foreground"
      >
        <Icon className="size-5" />
      </span>
      <div className="min-w-0 space-y-1">
        <p className="font-semibold [overflow-wrap:anywhere]">{title}</p>
        <p className="text-sm text-muted-foreground [overflow-wrap:anywhere]">{description}</p>
        {actions && <div className="flex flex-wrap gap-2 pt-2">{actions}</div>}
      </div>
    </div>
  );
}
