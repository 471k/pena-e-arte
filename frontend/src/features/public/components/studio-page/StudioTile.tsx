import { cn } from "@/shared/utils/cn";
import { initialsOf } from "./studioAddress";

/** The studio's square: its logo, else its initials. White behind a logo: a black logo with a transparent background would
 *  vanish on the dark page. `className` sets the size, and the size of the initials. */
export function StudioTile({ name, logoUrl, className }: { name: string; logoUrl: string | null | undefined; className: string }) {
  const box = cn("shrink-0 overflow-hidden rounded-lg border", className);
  if (logoUrl) return <img src={logoUrl} alt="" className={cn(box, "bg-white object-contain")} />;
  return (
    <div aria-hidden="true" className={cn(box, "flex select-none items-center justify-center bg-accent font-semibold text-accent-foreground")}>
      {initialsOf(name)}
    </div>
  );
}
