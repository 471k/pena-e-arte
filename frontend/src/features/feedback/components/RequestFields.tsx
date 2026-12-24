import type { ReactElement, ReactNode } from "react";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Label } from "@/shared/components/ui/label";

const SUPPORT_EMAIL: string = import.meta.env.VITE_CONTACT_EMAIL ?? "support@tattooos.co";

interface FieldProps {
  id: string;
  label: string;
  error: string | undefined;
  children: ReactNode;
}

export function Field({ id, label, error, children }: FieldProps): ReactElement {
  return (
    <div className="space-y-1.5">
      <Label htmlFor={id}>{label}</Label>
      {children}
      <FieldError id={id} error={error} />
    </div>
  );
}

export function FieldError({ id, error }: { id: string; error: string | undefined }): ReactElement | null {
  return error === undefined ? null : <p id={`${id}-error`} className="text-xs text-destructive-text">{error}</p>;
}

/** The send button, and over it what went wrong. It stays while they try again, and so does what they wrote. */
export function SendRow({ isLoading, isError }: { isLoading: boolean; isError: boolean }): ReactElement {
  return (
    <>
      {isError && (
        <p role="alert" className="text-sm text-destructive-text">
          That didn&apos;t go through. Try again, or write to{" "}
          <a href={`mailto:${SUPPORT_EMAIL}`} className="underline underline-offset-2">{SUPPORT_EMAIL}</a>.
        </p>
      )}
      <Button type="submit" size="sm" disabled={isLoading} className="min-h-10 w-full">
        {isLoading && <Loader2 className="mr-1.5 h-4 w-4 animate-spin" aria-hidden="true" />}
        Send message
      </Button>
    </>
  );
}
