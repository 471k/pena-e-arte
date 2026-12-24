import { z } from "zod";
import { cn } from "@/shared/utils/cn";

/** A request's text, with the same limits as the server's. */
export const requestText = z.string().trim()
  .min(10, "Tell us a bit more, at least 10 characters.")
  .max(2000, "That's too long. Keep it under 2,000 characters.");

/** What a field needs so a screen reader hears its error with it. */
export const fieldProps = (id: string, error: string | undefined) => ({
  id, "aria-invalid": error !== undefined, "aria-describedby": error !== undefined ? `${id}-error` : undefined,
  className: cn(error !== undefined && "border-destructive-text"),
});
