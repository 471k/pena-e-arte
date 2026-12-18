import { Ban } from "lucide-react";
import { cn } from "@/shared/utils/cn";
import { AppointmentStatus } from "../appointment.types";
import { STATUS_KEY_ORDER, STATUS_WORD, statusShapeClass } from "./statusShape";

/** The status shapes' parts that render (REDESIGN-INK D13); the classes and words are in statusShape.ts. */

/** The status in words; No show adds its circle-slash. */
export function StatusWord({ status, className }: { status: AppointmentStatus; className?: string }) {
  if (status === AppointmentStatus.NoShow) {
    return (
      <span className={cn("inline-flex items-center gap-1 text-warning-text", className)}>
        <Ban className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
        {STATUS_WORD[status]}
      </span>
    );
  }
  return <span className={className}>{STATUS_WORD[status]}</span>;
}

/** The key under a timeline: a small swatch of each shape and its word. */
export function StatusShapeKey({ className }: { className?: string }) {
  return (
    <ul aria-label="What the shapes mean" className={cn("flex flex-wrap gap-x-6 gap-y-2 text-sm", className)}>
      {STATUS_KEY_ORDER.map((status) => (
        <li key={status} className="flex items-center gap-2">
          <span aria-hidden="true" className={cn("inline-block h-4 w-7 shrink-0 rounded-sm", statusShapeClass(status))} />
          {STATUS_WORD[status]}
        </li>
      ))}
    </ul>
  );
}
