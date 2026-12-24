import * as React from "react";

type FocusHandler = ((event: Event) => void) | undefined;

/** The element to go back to: the opener itself or, for an item of a menu that is gone by then, the button that opened the menu. */
export function openerOf(element: Element | null): HTMLElement | null {
  if (!(element instanceof HTMLElement) || element === document.body) return null;
  const labelledBy = element.closest('[role="menu"]')?.getAttribute("aria-labelledby");
  return (labelledBy ? document.getElementById(labelledBy) : null) ?? element;
}

/** Nothing on the page has the focus: the browser put it on the body when the dialog went. */
const isLost = (): boolean => !document.activeElement || document.activeElement === document.body;

/**
 * Gives the keyboard its place back when a dialog closes (DIALOG-FOCUS, 23 Dec 2026). Radix returns the focus to the
 * dialog's own Trigger; a dialog opened from state has none, and Radix then leaves the focus on the page's body, so the
 * next Tab starts at the top of the page.
 *
 * - Back to what had the focus when it opened. If that is gone (its row was deleted) or can't take the focus any more
 *   (switched off while it saves), to the page's heading, without scrolling there.
 * - Whatever has taken the focus by itself in the meantime keeps it: a dialog that opened from this one, the first field of
 *   the page this one led to.
 * - Nothing had the focus on opening (Safari doesn't focus a clicked button): closing is left to Radix and its Trigger.
 * - A dialog that handles closing itself, with `event.preventDefault()` in its own `onCloseAutoFocus`, keeps doing so.
 */
export function useReturnFocus(onOpen: FocusHandler, onClose: FocusHandler): { onOpenAutoFocus: (event: Event) => void; onCloseAutoFocus: (event: Event) => void } {
  const opener = React.useRef<HTMLElement | null>(null);
  return {
    onOpenAutoFocus: (event) => {
      opener.current = openerOf(document.activeElement);
      onOpen?.(event);
    },
    onCloseAutoFocus: (event) => {
      onClose?.(event);
      if (event.defaultPrevented || !opener.current) return;
      event.preventDefault();
      if (!isLost()) return;
      opener.current.focus();
      if (!isLost()) return;
      const heading = document.querySelector<HTMLElement>("main h1, h1");
      if (!heading) return;
      if (!heading.hasAttribute("tabindex")) heading.setAttribute("tabindex", "-1");
      heading.focus({ preventScroll: true });
    },
  };
}
