import type { ReactNode } from "react";
import { Label } from "@/shared/components/ui/label";
import { cn } from "@/shared/utils/cn";

/** What ties a control to its help line and its error for a screen reader. */
export interface FieldAria {
  id: string;
  "aria-invalid": boolean;
  "aria-describedby": string | undefined;
}

/** One labelled field of the sign-up forms: its control, its help line and its error. */
export function RegisterField({ id, label, optional, error, help, className, children }: {
  id: string;
  label: string;
  optional?: boolean;
  error?: string;
  help?: ReactNode;
  className?: string;
  children: (aria: FieldAria) => ReactNode;
}) {
  const describedBy = [help ? `${id}-help` : "", error ? `${id}-error` : ""].filter(Boolean).join(" ");
  return (
    <div className={cn("space-y-1.5", className)}>
      <Label htmlFor={id}>
        {label}
        {optional && <span className="font-normal text-muted-foreground"> (optional)</span>}
      </Label>
      {children({ id, "aria-invalid": Boolean(error), "aria-describedby": describedBy || undefined })}
      {help && <div id={`${id}-help`} className="text-xs text-muted-foreground">{help}</div>}
      {error && <p id={`${id}-error`} className="text-xs text-destructive-text">{error}</p>}
    </div>
  );
}
