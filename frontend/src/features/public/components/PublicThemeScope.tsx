import type { ReactNode } from "react";
import type { PublicTheme } from "./PublicContentLayout";

/**
 * FU8 (6 Dec 2026): the brand accents for public pages that don't render inside PublicContentLayout (Discover, the
 * studio and artist portfolio pages, the signed-out 404). Same `data-theme="public"` scope (index.css), on a
 * `display: contents` wrapper: it draws no box, so layout is unchanged, while the custom properties still inherit to
 * every state the page renders (loading, error, not found), each of which has its own root.
 *
 * 7 Dec 2026: also sign-in, client sign-up, the payment return page and the guest booking page. Their buttons were
 * raw violet classes; as tokens they need a scope to stay brand violet (unscoped, `primary` is the neutral near-black).
 *
 * REDESIGN-INK (18 Dec 2026): `theme="public-ink"`, the always-dark ink palette, is what Home (through
 * PublicContentLayout), Discover and /register show. The router's `inInk` routes (router.tsx) are the list: today
 * /discover and /register. Every other page keeps the default.
 */
export function PublicThemeScope({ children, theme = "public" }: { children: ReactNode; theme?: PublicTheme }) {
  return (
    <div data-theme={theme} className="contents">
      {children}
    </div>
  );
}
