import { cn } from "@/shared/utils/cn";

/**
 * The needle that marks "now" (REDESIGN-INK P3 and P4): the brand cartridge drawn needle-down, from the paths of
 * public/brand/after-hours/1.0.0/marks/cartridge-compact-on-dark.svg without its 45° turn (D3: this reads the brand
 * file's geometry; the file itself is unchanged). The tip is the bottom centre of the box (x 64, y 124), so a parent
 * can stand it on a line. Body in the foreground colour, band in the primary (5.49:1 light / 3.48:1 dark on the
 * canvas). Decorative: the time beside it is the information.
 */
export function CartridgeNeedle({ className }: { className?: string }) {
  return (
    <svg
      viewBox="42 4 44 120"
      aria-hidden="true"
      focusable="false"
      className={cn("block forced-colors:hidden", className)}
    >
      <path className="fill-foreground" d="M59 20V9Q64 5 69 9V20Z" />
      <ellipse className="fill-foreground" cx="64" cy="23" rx="18" ry="3" />
      <path className="fill-primary" d="M46 23Q64 29 82 23V31Q64 37 46 31Z" />
      <path
        className="fill-foreground"
        fillRule="evenodd"
        d="M48 33Q64 37 80 33V59Q84 61 84 64V66Q84 69 80 69L73 92Q72 97 69 102L68 112H60L59 102Q56 97 55 92L48 69Q44 69 44 66V64Q44 61 48 59Z M53 71C52 63 76 63 75 71L71 85C69 92 59 92 57 85Z"
      />
      <path className="fill-foreground" d="M62 113H66V124H62Z" />
    </svg>
  );
}
