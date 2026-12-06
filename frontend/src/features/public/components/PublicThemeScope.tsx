import type { ReactNode } from "react";

/**
 * FU8 (6 Dec 2026): the brand accents for public pages that don't render inside PublicContentLayout (Discover, the
 * studio and artist portfolio pages, the signed-out 404). Same `data-theme="public"` scope (index.css), on a
 * `display: contents` wrapper: it draws no box, so layout is unchanged, while the custom properties still inherit to
 * every state the page renders (loading, error, not found), each of which has its own root.
 */
export function PublicThemeScope({ children }: { children: ReactNode }) {
  return (
    <div data-theme="public" className="contents">
      {children}
    </div>
  );
}
