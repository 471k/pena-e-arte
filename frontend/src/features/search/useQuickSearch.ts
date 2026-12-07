import { useCallback, useEffect, useState } from "react";

/**
 * The quick search's open state for a staff layout, plus its shortcut: Ctrl K (⌘K on Apple devices) from anywhere
 * in the signed-in app, including while typing in a field, as command palettes do. Pressing it again closes it.
 */
export function useQuickSearch(): { open: boolean; setOpen: (open: boolean) => void; show: () => void } {
  const [open, setOpen] = useState(false);

  // A keyboard shortcut is a DOM listener, which is what an effect is for.
  useEffect(() => {
    function handler(e: KeyboardEvent) {
      if (!(e.ctrlKey || e.metaKey) || e.shiftKey || e.altKey || e.key.toLowerCase() !== "k") return;
      // Firefox uses Ctrl K for its own search bar, Chrome for the address bar.
      e.preventDefault();
      setOpen((current) => !current);
    }
    window.addEventListener("keydown", handler);
    return () => window.removeEventListener("keydown", handler);
  }, []);

  const show = useCallback(() => setOpen(true), []);

  return { open, setOpen, show };
}
