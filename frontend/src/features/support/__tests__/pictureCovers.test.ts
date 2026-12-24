import { describe, expect, it } from "vitest";
import type { PictureArea } from "@/shared/uploads/prepareImage";
import { coverAround, coverBetween, growCover, moveCover, nextCover, resizeCover, whereCoverIs, WHOLE_PICTURE } from "../pictureCovers";

const COVER: PictureArea = { x: 0.4, y: 0.4, width: 0.2, height: 0.1 };
const near = (area: PictureArea) => Object.fromEntries(Object.entries(area).map(([key, value]) => [key, expect.closeTo(value as number, 5)]));

function expectInside({ x, y, width, height }: PictureArea): void {
  for (const edge of [x, y, x + width, y + height]) {
    expect(edge).toBeGreaterThanOrEqual(-1e-9);
    expect(edge).toBeLessThanOrEqual(1 + 1e-9);
  }
  expect(Math.min(width, height)).toBeGreaterThan(0);
}

describe("covers on a picture", () => {
  it("move, and stop at the picture's edges", () => {
    expect(moveCover(COVER, 0.1, -0.1)).toEqual(near({ ...COVER, x: 0.5, y: 0.3 }));
    expect(moveCover(COVER, 5, 5)).toEqual(near({ ...COVER, x: 0.8, y: 0.9 }));
    expect(moveCover(COVER, -5, -5)).toEqual(near({ ...COVER, x: 0, y: 0 }));
  });

  it("change size at the right and the bottom, never to nothing and never past the picture", () => {
    expect(resizeCover(COVER, 0.1, 0.1)).toEqual(near({ ...COVER, width: 0.3, height: 0.2 }));
    expect(resizeCover(COVER, 5, 5)).toEqual(near({ ...COVER, width: 0.6, height: 0.6 }));
    expectInside(resizeCover(COVER, -5, -5));
  });

  it("grow and shrink around their middle", () => {
    expect(growCover(COVER, 0.02)).toEqual(near({ x: 0.38, y: 0.38, width: 0.24, height: 0.14 }));
    expect(growCover(WHOLE_PICTURE, 0.02)).toEqual(near(WHOLE_PICTURE));
    expectInside(growCover(COVER, -5));
    expectInside(growCover({ x: 0, y: 0, width: 0.1, height: 0.1 }, 0.3));
  });

  it("are drawn from any corner to the opposite one, also when the line leaves the picture", () => {
    const drawn = near({ x: 0.2, y: 0.3, width: 0.5, height: 0.4 });
    expect(coverBetween({ x: 0.2, y: 0.3 }, { x: 0.7, y: 0.7 })).toEqual(drawn);
    expect(coverBetween({ x: 0.7, y: 0.7 }, { x: 0.2, y: 0.3 })).toEqual(drawn);
    expect(coverBetween({ x: 0.5, y: 0.5 }, { x: 1.4, y: -0.2 })).toEqual(near({ x: 0.5, y: 0, width: 0.5, height: 0.5 }));
  });

  it("start inside the picture, wherever it was tapped, and new ones from the keyboard don't hide each other", () => {
    for (const x of [0, 0.5, 1]) for (const y of [0, 0.5, 1]) expectInside(coverAround({ x, y }));
    const rows = [0, 1, 2, 3, 4].map((count) => nextCover(count).y);
    expect(new Set(rows).size).toBe(5);
    for (let count = 0; count < 12; count += 1) expectInside(nextCover(count));
  });

  it("say where they are", () => {
    expect(whereCoverIs(COVER)).toBe("40% from the left, 40% from the top, 20% wide, 10% high");
  });
});
