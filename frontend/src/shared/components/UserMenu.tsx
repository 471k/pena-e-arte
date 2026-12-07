import { useCallback, useRef, useState } from "react";
import { ChevronDown, Lock, LogOut, Mail, MonitorSmartphone } from "lucide-react";
import { Link } from "react-router-dom";
import type { ReactNode } from "react";
import { UserChip } from "./UserChip";
import { useUserChipText } from "./useUserChipText";
import { useClickOutside } from "@/shared/hooks/useClickOutside";
import { useEscapeKey }    from "@/shared/hooks/useEscapeKey";

/** `context`: which studio and role (S08), passed by the studio layouts. The menu exists at every width and text
 *  size, so it is where that line is always reachable; the header's copy only shows when there's room. */
/** `compact`: the folded header (useHeaderFold) shows the avatar alone, as a phone does. */
export function UserMenu({ onLogout, context, compact = false }: { onLogout: () => void; context?: ReactNode; compact?: boolean }) {
  const [open, setOpen] = useState(false);
  const ref = useRef<HTMLDivElement>(null);
  const close = useCallback(() => setOpen(false), []);
  // WCAG 2.5.3: the chip shows the name and role, so the name says them first, in that order, then what the button
  // opens. "User menu" alone left out every word on the button. While the user loads there is no visible text.
  const chipText = useUserChipText();
  const accessibleName = chipText ? `${chipText.displayName}, ${chipText.roleLabel}, user menu` : "User menu";

  useClickOutside(ref, open, close);
  useEscapeKey(open, close);

  return (
    <div ref={ref} className="relative">
      <button
        onClick={() => setOpen((v) => !v)}
        aria-label={accessibleName}
        aria-expanded={open}
        aria-haspopup="true"
        className="flex items-center gap-[4px] rounded-md px-[8px] py-1.5 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
      >
        <UserChip compact={compact} />
        {/* The padding, gap and this decorative chevron are px so 200% text does not double them: together with the
            header's own px spacing that keeps this menu on a 320px screen (they were 32px of its 68px overflow). */}
        <ChevronDown className="size-[12px] text-muted-foreground/70" />
      </button>

      {open && (
        // max-w keeps the open menu on screen: w-56 is 448px at 200% text, which put its left edge 132px off a
        // 320px screen with the labels cut off. Capped, it ends 28px from the left edge at 320px and 16px at 360px.
        <div className="absolute right-0 top-full mt-1 w-56 max-w-[calc(100vw-32px)] rounded-md border bg-background shadow-md z-50 py-1">
          {context && <div className="px-3 py-2 border-b mb-1 empty:hidden">{context}</div>}
          <Link
            to="/account/change-password"
            onClick={close}
            className="flex items-center gap-2 w-full px-3 py-2 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
          >
            <Lock className="h-4 w-4" />
            Change password
          </Link>
          <Link
            to="/account/change-email"
            onClick={close}
            className="flex items-center gap-2 w-full px-3 py-2 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
          >
            <Mail className="h-4 w-4" />
            Change email
          </Link>
          <Link
            to="/account/devices"
            onClick={close}
            className="flex items-center gap-2 w-full px-3 py-2 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
          >
            <MonitorSmartphone className="h-4 w-4" />
            Signed-in devices
          </Link>
          <div className="my-1 border-t" />
          <button
            onClick={() => { close(); onLogout(); }}
            className="flex items-center gap-2 w-full px-3 py-2 text-sm text-muted-foreground hover:text-foreground hover:bg-muted transition-colors"
          >
            <LogOut className="h-4 w-4" />
            Log out
          </button>
        </div>
      )}
    </div>
  );
}
