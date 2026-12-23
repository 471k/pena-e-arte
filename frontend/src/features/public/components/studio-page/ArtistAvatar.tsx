import { cn } from "@/shared/utils/cn";
import { initialsOf } from "./studioAddress";

/** An artist's photo, else their initials. `className` sets the size, and the size of the initials. */
export function ArtistAvatar({ name, profileImageUrl, className }: { name: string; profileImageUrl: string | null; className: string }) {
  if (profileImageUrl) {
    return <img src={profileImageUrl} alt={`Profile photo of ${name}`} className={cn("shrink-0 rounded-full object-cover", className)} />;
  }
  return (
    <div
      aria-hidden="true"
      className={cn("flex shrink-0 select-none items-center justify-center rounded-full bg-accent font-semibold text-accent-foreground", className)}
    >
      {initialsOf(name)}
    </div>
  );
}
