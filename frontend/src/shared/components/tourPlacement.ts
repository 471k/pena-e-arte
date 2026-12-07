/** The gap the tour popover keeps from the screen's edges, in px. */
export const SCREEN_MARGIN = 8;

/** How far (px, negative = up) a box from `top` to `bottom` must move to sit inside a screen `viewportHeight` tall,
 *  keeping a small margin. The top edge wins when the box is taller than the screen: the title stays readable and
 *  the rest scrolls. */
export function shiftIntoView(top: number, bottom: number, viewportHeight: number): number {
  let shift = 0;
  if (bottom > viewportHeight - SCREEN_MARGIN) shift = viewportHeight - SCREEN_MARGIN - bottom;
  if (top + shift < SCREEN_MARGIN) shift = SCREEN_MARGIN - top;
  return Math.round(shift);
}
