import { vi } from "vitest";

/** What a covered picture holds here, in place of real bytes. */
export const COVERED = "drawn again, with its covers";

export interface FakePictures {
  /** Every painted area, in pixels of a picture of 1000 by 500. */
  painted: number[][];
  /** Previews that were given back. */
  revoked: string[];
}

/**
 * jsdom has no canvas, no createImageBitmap and no addresses for files, so this stands in for them. What a picture really
 * looks like after covering is checked in a browser (e2e/support-screenshots.spec.ts). Undone by `vi.unstubAllGlobals()`
 * and `vi.restoreAllMocks()`.
 */
export function fakePictures(): FakePictures {
  const fake: FakePictures = { painted: [], revoked: [] };
  let count: number = 0;
  vi.stubGlobal("createImageBitmap", () => Promise.resolve({ width: 1000, height: 500, close: () => undefined }));
  vi.stubGlobal("URL", Object.assign(URL, {
    createObjectURL: () => `blob:picture-${(count += 1)}`,
    revokeObjectURL: (url: string) => { fake.revoked.push(url); },
  }));
  vi.spyOn(HTMLCanvasElement.prototype, "getContext").mockReturnValue({
    drawImage: () => undefined, fillRect: (...area: number[]) => { fake.painted.push(area); },
  } as unknown as RenderingContext);
  vi.spyOn(HTMLCanvasElement.prototype, "toBlob").mockImplementation((done: BlobCallback, type?: string) => done(new Blob([COVERED], { type })));
  return fake;
}

export const pictureFile = (name = "screen.webp", type = "image/webp"): File => new File(["as it was picked, with names in it"], name, { type });
