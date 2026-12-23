import type { ReactNode } from "react";

interface FieldAria {
  id: string;
  "aria-invalid": boolean;
  "aria-describedby": string | undefined;
  className: string;
}

interface AccountFieldProps {
  id: string;
  label: string;
  error?: string;
  help?: string;
  /** The id of a message elsewhere on the page that also describes this field (a refused sign-in). */
  messageId?: string;
  children: (aria: FieldAria) => ReactNode;
}

/** One labelled field of the account pages: 48px high, 16px text, with its help line and its error. */
export function AccountField({ id, label, error, help, messageId, children }: AccountFieldProps) {
  const describedBy = [messageId, help ? `${id}-help` : "", error ? `${id}-error` : ""].filter(Boolean).join(" ");
  return (
    <div className="space-y-2">
      <label htmlFor={id} className="block font-medium">{label}</label>
      {children({ id, "aria-invalid": Boolean(error ?? messageId), "aria-describedby": describedBy || undefined, className: "h-12 px-3.5 text-base" })}
      {help && <p id={`${id}-help`} className="text-sm text-muted-foreground">{help}</p>}
      {error && <p id={`${id}-error`} className="text-sm text-destructive-text" role="alert">{error}</p>}
    </div>
  );
}
