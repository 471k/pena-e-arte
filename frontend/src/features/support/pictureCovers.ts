import type { PictureArea } from "@/shared/uploads/prepareImage";

/** Where someone points, as shares of the picture's width and height. */
export interface PicturePoint {
  x: number;
  y: number;
}

export const WHOLE_PICTURE: PictureArea = { x: 0, y: 0, width: 1, height: 1 };

/** One line of text on a phone's screenshot, more or less. */
const NEW = { width: 0.3, height: 0.06 } as const;
/** Small enough for a word, large enough to be found again. */
const SMALLEST = 0.02;

const clamp = (value: number, min: number, max: number): number => Math.min(Math.max(value, min), max);

/** A new cover around a point, inside the picture. */
export function coverAround({ x, y }: PicturePoint): PictureArea {
  return moveCover({ x: x - NEW.width / 2, y: y - NEW.height / 2, ...NEW }, 0, 0);
}

/** A new cover for the keyboard: in the middle, and each next one a little lower, so none hides another. */
export function nextCover(count: number): PictureArea {
  return coverAround({ x: 0.5, y: 0.5 + ((count * 0.08) % 0.4) });
}

/** From one corner to the opposite one, whichever way it was drawn. */
export function coverBetween(from: PicturePoint, to: PicturePoint): PictureArea {
  const [left, right] = [Math.min(from.x, to.x), Math.max(from.x, to.x)].map((x) => clamp(x, 0, 1));
  const [top, bottom] = [Math.min(from.y, to.y), Math.max(from.y, to.y)].map((y) => clamp(y, 0, 1));
  return { x: left, y: top, width: right - left, height: bottom - top };
}

export function moveCover(cover: PictureArea, dx: number, dy: number): PictureArea {
  return { ...cover, x: clamp(cover.x + dx, 0, 1 - cover.width), y: clamp(cover.y + dy, 0, 1 - cover.height) };
}

/** Its right and lower edges move, the other two stay. */
export function resizeCover(cover: PictureArea, dx: number, dy: number): PictureArea {
  return { ...cover, width: clamp(cover.width + dx, SMALLEST, 1 - cover.x), height: clamp(cover.height + dy, SMALLEST, 1 - cover.y) };
}

/** Every edge moves out by this much, or in when it is less than nothing. */
export function growCover(cover: PictureArea, by: number): PictureArea {
  const width: number = clamp(cover.width + 2 * by, SMALLEST, 1);
  const height: number = clamp(cover.height + 2 * by, SMALLEST, 1);
  return moveCover({ x: cover.x + (cover.width - width) / 2, y: cover.y + (cover.height - height) / 2, width, height }, 0, 0);
}

const percent = (share: number): string => `${Math.round(share * 100)}%`;

/** For someone who hears the page. */
export const whereCoverIs = ({ x, y, width, height }: PictureArea): string =>
  `${percent(x)} from the left, ${percent(y)} from the top, ${percent(width)} wide, ${percent(height)} high`;
