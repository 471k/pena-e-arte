import { CircleAlert, CircleCheck, Clock3, Info, type LucideIcon } from "lucide-react";
import * as React from "react";
import { cn } from "@/shared/utils/cn";

export type StatusMessageKind = "error" | "wait" | "info" | "success";

const KINDS: Record<StatusMessageKind, { Icon: LucideIcon; tone: string }> = {
  error:   { Icon: CircleAlert, tone: "border-destructive-text [&>svg]:text-destructive-text" },
  wait:    { Icon: Clock3,      tone: "border-warning-text [&>svg]:text-warning-text" },
  info:    { Icon: Info,        tone: "border-info-text [&>svg]:text-info-text" },
  success: { Icon: CircleCheck, tone: "border-success-text [&>svg]:text-success-text" },
};

interface StatusMessageProps {
  kind: StatusMessageKind;
  children: React.ReactNode;
  id?: string;
  className?: string;
}

/** The one message box of the account pages. The kind is told by the icon as well as the colour; the text stays in the
 *  page's own colour. An error interrupts a screen reader, the others wait their turn. Focusable, so a form can move
 *  the keyboard to it. */
export const StatusMessage = React.forwardRef<HTMLDivElement, StatusMessageProps>(
  ({ kind, children, id, className }, ref) => {
    const { Icon, tone } = KINDS[kind];
    return (
      <div
        ref={ref}
        id={id}
        tabIndex={-1}
        role={kind === "error" ? "alert" : "status"}
        className={cn("flex gap-3 rounded-md border bg-card px-4 py-3.5 text-base text-foreground focus:outline-hidden", tone, className)}
      >
        <Icon className="mt-0.5 size-[22px] shrink-0" strokeWidth={1.75} aria-hidden="true" />
        <div className="min-w-0">{children}</div>
      </div>
    );
  },
);
StatusMessage.displayName = "StatusMessage";
