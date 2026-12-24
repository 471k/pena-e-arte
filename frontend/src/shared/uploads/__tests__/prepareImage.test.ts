import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { prepareImage, UNREADABLE_IMAGE_MESSAGE, type PrepareImageOptions } from "@/shared/uploads/prepareImage";

// jsdom has neither createImageBitmap nor a canvas, so this file stands in for both and checks what is asked of them.
// studio-public-page-settings.spec.ts runs the real thing in a browser, with a photo that carries a GPS position.

const LOGO: PrepareImageOptions = { maxEdge: 512, quality: 0.85, keepTransparency: "always" };
const COVER: PrepareImageOptions = { maxEdge: 2000, quality: 0.85, keepTransparency: "never" };
const PORTFOLIO: PrepareImageOptions = { maxEdge: 2400, quality: 0.85, keepTransparency: "if-any" };

const close = vi.fn();
const createBitmap = vi.fn();
const drawImage = vi.fn();
const fillRect = vi.fn();
let size = { width: 0, height: 0 };
/** What this browser can write; anything else comes back as a PNG, as the canvas standard says. */
let writable = ["image/jpeg", "image/png", "image/webp"];
let writes: { type: string; quality: number; width: number; height: number }[] = [];
let nothingWritten = false;
/** The alpha of one pixel in the small copy that is searched for see-through parts; the others are solid. */
let alpha = 255;
const getImageData = vi.fn((_x: number, _y: number, w: number, h: number) => {
  const data = new Uint8ClampedArray(w * h * 4).fill(255);
  data[data.length - 1] = alpha;
  return { data };
});

beforeEach(() => {
  writable = ["image/jpeg", "image/png", "image/webp"];
  writes = [];
  nothingWritten = false;
  alpha = 255;
  createBitmap.mockImplementation(() => Promise.resolve({ ...size, close }));
  vi.stubGlobal("createImageBitmap", createBitmap);
  vi.spyOn(HTMLCanvasElement.prototype, "getContext")
    .mockReturnValue({ drawImage, fillRect, getImageData } as unknown as RenderingContext);
  vi.spyOn(HTMLCanvasElement.prototype, "toBlob").mockImplementation(
    function (this: HTMLCanvasElement, callback: BlobCallback, type = "image/png", quality?: number) {
      writes.push({ type, quality: quality ?? 1, width: this.width, height: this.height });
      callback(nothingWritten ? null : new Blob(["small"], { type: writable.includes(type) ? type : "image/png" }));
    },
  );
});
afterEach(() => { vi.restoreAllMocks(); vi.unstubAllGlobals(); vi.clearAllMocks(); });

function picture(type: string, width: number, height: number): File {
  size = { width, height };
  return new File(["original with its hidden details"], "IMG_2041.jpg", { type });
}

describe("prepareImage", () => {
  it.each([
    ["wide", 6000, 4000, COVER, 2000, 1333],
    ["tall", 3000, 4000, COVER, 1500, 2000],
    ["square, as a logo", 1024, 1024, LOGO, 512, 512],
    ["wide, for a portfolio", 6000, 4000, PORTFOLIO, 2400, 1600],
    ["tall, for a portfolio", 3000, 4000, PORTFOLIO, 1800, 2400],
    ["one very long side", 9000, 2, LOGO, 512, 1],
  ])("shrinks a %s picture to the longest side allowed", async (_name, width, height, options, toWidth, toHeight) => {
    const small = await prepareImage(picture("image/jpeg", width, height), options);
    expect(drawImage).toHaveBeenCalledWith(expect.anything(), 0, 0, toWidth, toHeight);
    expect(writes).toEqual([{ type: "image/jpeg", quality: 0.85, width: toWidth, height: toHeight }]);
    expect(small.type).toBe("image/jpeg");
  });

  it("never enlarges a small picture, but still draws it again, so nothing hidden in the file goes along", async () => {
    const original = picture("image/jpeg", 300, 200);
    const small = await prepareImage(original, COVER);
    expect(writes).toEqual([{ type: "image/jpeg", quality: 0.85, width: 300, height: 200 }]);
    expect(small).not.toBe(original);
    expect(await small.text()).toBe("small");
  });

  it("asks for the turn the phone recorded to be applied", async () => {
    const original = picture("image/jpeg", 300, 200);
    await prepareImage(original, COVER);
    expect(createBitmap).toHaveBeenCalledWith(original, { imageOrientation: "from-image" });
  });

  it.each(["image/png", "image/webp"])("keeps a logo's type (%s), so its see-through parts stay", async (type) => {
    const small = await prepareImage(picture(type, 900, 900), LOGO);
    expect(small.type).toBe(type);
    expect(fillRect).not.toHaveBeenCalled();
  });

  it("saves a PNG photo as a JPEG, on white", async () => {
    const small = await prepareImage(picture("image/png", 900, 600), COVER);
    expect(small.type).toBe("image/jpeg");
    expect(small.name).toBe("picture.jpg");
    expect(fillRect).toHaveBeenCalledWith(0, 0, 900, 600);
  });

  it("keeps a WebP photo as WebP", async () => {
    expect((await prepareImage(picture("image/webp", 900, 600), COVER)).type).toBe("image/webp");
  });

  it("where the browser can't write WebP: a photo becomes a JPEG, never a huge PNG; a logo a PNG", async () => {
    writable = ["image/jpeg", "image/png"];
    expect((await prepareImage(picture("image/webp", 900, 600), COVER)).type).toBe("image/jpeg");
    const logo = await prepareImage(picture("image/webp", 900, 600), LOGO);
    expect(logo.type).toBe("image/png");
    expect(logo.name).toBe("picture.png");
  });

  it.each(["image/png", "image/webp"])("for a portfolio, a %s without see-through parts becomes a JPEG", async (type) => {
    expect((await prepareImage(picture(type, 4000, 3000), PORTFOLIO)).type).toBe("image/jpeg");
    expect(getImageData).toHaveBeenCalledWith(0, 0, 200, 150); // searched on a small copy, not on the full picture
  });

  it.each(["image/png", "image/webp"])("for a portfolio, a %s with a see-through part becomes a PNG, not on black or white", async (type) => {
    alpha = 0;
    const small = await prepareImage(picture(type, 4000, 3000), PORTFOLIO);
    expect(small.type).toBe("image/png");
    expect(small.name).toBe("picture.png");
    expect(fillRect).not.toHaveBeenCalled();
  });

  it("doesn't search a JPEG: it can't have see-through parts", async () => {
    await prepareImage(picture("image/jpeg", 4000, 3000), PORTFOLIO);
    expect(getImageData).not.toHaveBeenCalled();
  });

  it("leaves the picked file's own name behind", async () => {
    expect((await prepareImage(picture("image/jpeg", 10, 10), COVER)).name).toBe("picture.jpg");
  });

  it("paints covers solid black over the picture, rounded outwards, before it is written", async () => {
    const context = { drawImage, fillRect, getImageData, fillStyle: "" };
    const painted: unknown[][] = [];
    fillRect.mockImplementation((...area: number[]) => { painted.push([context.fillStyle, ...area, drawImage.mock.calls.length, writes.length]); });
    vi.mocked(HTMLCanvasElement.prototype.getContext).mockReturnValue(context as unknown as RenderingContext);

    await prepareImage(picture("image/webp", 1000, 500), { ...COVER, covers: [{ x: 0.1003, y: 0.5, width: 0.2, height: 0.1009 }, { x: 0, y: 0, width: 1, height: 1 }] });

    // 100.3 to 300.3 across and 250 to 300.45 down; drawn once by then, and nothing written yet.
    expect(painted).toEqual([["#000000", 100, 250, 201, 51, 1, 0], ["#000000", 0, 0, 1000, 500, 1, 0]]);
    expect(writes).toHaveLength(1);
  });

  it("refuses a file the browser can't open", async () => {
    createBitmap.mockRejectedValue(new DOMException("The source image could not be decoded.", "InvalidStateError"));
    await expect(prepareImage(picture("image/png", 10, 10), LOGO)).rejects.toThrow(UNREADABLE_IMAGE_MESSAGE);
  });

  it("refuses a type we don't take without opening it", async () => {
    await expect(prepareImage(picture("image/heic", 10, 10), LOGO)).rejects.toThrow(UNREADABLE_IMAGE_MESSAGE);
    expect(createBitmap).not.toHaveBeenCalled();
  });

  it("refuses an empty picture, and one that can't be written", async () => {
    await expect(prepareImage(picture("image/png", 0, 0), LOGO)).rejects.toThrow(UNREADABLE_IMAGE_MESSAGE);
    nothingWritten = true;
    await expect(prepareImage(picture("image/png", 10, 10), LOGO)).rejects.toThrow(UNREADABLE_IMAGE_MESSAGE);
    expect(close).toHaveBeenCalledTimes(2); // the opened picture is let go either way
  });
});
