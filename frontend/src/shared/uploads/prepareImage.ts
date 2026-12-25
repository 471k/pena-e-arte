import { ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";

export const UNREADABLE_IMAGE_MESSAGE = "We couldn’t read this picture. Try a JPEG, PNG or WebP.";

/** A part of a picture. Each number is a share of its width or height, from 0 to 1. */
export interface PictureArea {
  x: number;
  y: number;
  width: number;
  height: number;
}

export interface PrepareImageOptions {
  /** The longest side of the result, in pixels. A smaller picture is never enlarged. */
  maxEdge: number;
  /** 0 to 1, for JPEG and WebP. PNG has no quality setting. */
  quality: number;
  /**
   * What happens to see-through parts, which only a PNG or WebP can have:
   * - "always": the picture keeps its type (a logo, whose sharp edges a JPEG would blur too);
   * - "if-any": a picture that has them becomes a PNG, any other a JPEG (a portfolio, where most are photos);
   * - "never": they turn white; a PNG becomes a JPEG (a cover photo).
   */
  keepTransparency: "always" | "if-any" | "never";
  /** Painted solid black before the picture is written, so what was under them isn't in the result. */
  covers?: PictureArea[];
}

/**
 * Makes a picture ready for a public page, in the browser, before it is uploaded: small enough to open quickly, and
 * without the details hidden in the file, such as where a phone took it. The picture is ALWAYS drawn again, even when it
 * is small already, because drawing it again is what leaves those details behind.
 *
 * Throws an Error with UNREADABLE_IMAGE_MESSAGE when the picture can't be read or written. A caller must never fall
 * back to the file as it was picked.
 */
export async function prepareImage(file: File, { maxEdge, quality, keepTransparency, covers = [] }: PrepareImageOptions): Promise<File> {
  if (!ACCEPTED_IMAGE_TYPES[file.type]) throw new Error(UNREADABLE_IMAGE_MESSAGE);

  let bitmap: ImageBitmap;
  try {
    // "from-image": the turn the phone recorded is applied now, because that record is one of the details that go.
    bitmap = await createImageBitmap(file, { imageOrientation: "from-image" });
  } catch {
    throw new Error(UNREADABLE_IMAGE_MESSAGE);
  }

  try {
    const longest = Math.max(bitmap.width, bitmap.height);
    if (bitmap.width === 0 || bitmap.height === 0) throw new Error(UNREADABLE_IMAGE_MESSAGE);
    const scale = Math.min(1, maxEdge / longest);

    const canvas = document.createElement("canvas");
    canvas.width = Math.max(1, Math.round(bitmap.width * scale));
    canvas.height = Math.max(1, Math.round(bitmap.height * scale));
    const context = canvas.getContext("2d");
    if (!context) throw new Error(UNREADABLE_IMAGE_MESSAGE);
    context.imageSmoothingQuality = "high";
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    cover(context, canvas, covers);

    const wanted = wantedType(file.type, keepTransparency, canvas);
    let blob = wanted === "image/jpeg" ? await asJpeg(canvas, context, quality) : await toBlob(canvas, wanted, quality);
    // A browser that can't write WebP (Safari) answers with a PNG. That keeps a logo's see-through parts, but a photo
    // as a PNG can be larger than the file it came from.
    if (blob.type !== wanted && keepTransparency === "never") blob = await asJpeg(canvas, context, quality);

    return new File([blob], `picture.${ACCEPTED_IMAGE_TYPES[blob.type]}`, { type: blob.type });
  } finally {
    bitmap.close();
  }
}

/** Rounded outwards to whole pixels, so no edge of what is under a cover shines through. */
function cover(context: CanvasRenderingContext2D, { width, height }: HTMLCanvasElement, areas: PictureArea[]): void {
  if (areas.length > 0) context.fillStyle = "#000000";
  for (const area of areas) {
    const left = Math.floor(area.x * width);
    const top = Math.floor(area.y * height);
    context.fillRect(left, top, Math.ceil((area.x + area.width) * width) - left, Math.ceil((area.y + area.height) * height) - top);
  }
}

function wantedType(type: string, keepTransparency: PrepareImageOptions["keepTransparency"], canvas: HTMLCanvasElement): string {
  if (type === "image/jpeg" || keepTransparency === "always") return type;
  if (keepTransparency === "never") return type === "image/png" ? "image/jpeg" : type;
  return hasSeeThroughParts(canvas) ? "image/png" : "image/jpeg";
}

/** Looked for on a small copy: reading every pixel of a large picture would freeze a phone for a moment. */
function hasSeeThroughParts(canvas: HTMLCanvasElement): boolean {
  const scale = Math.min(1, 200 / Math.max(canvas.width, canvas.height));
  const copy = document.createElement("canvas");
  copy.width = Math.max(1, Math.round(canvas.width * scale));
  copy.height = Math.max(1, Math.round(canvas.height * scale));
  const context = copy.getContext("2d");
  if (!context) throw new Error(UNREADABLE_IMAGE_MESSAGE);
  context.drawImage(canvas, 0, 0, copy.width, copy.height);
  const { data } = context.getImageData(0, 0, copy.width, copy.height);
  for (let alpha = 3; alpha < data.length; alpha += 4) {
    if (data[alpha] < 250) return true; // a little under 255, so rounding in the small copy isn't taken for a hole
  }
  return false;
}

/** JPEG has no see-through parts and browsers paint them black, so white goes behind the picture first. */
function asJpeg(canvas: HTMLCanvasElement, context: CanvasRenderingContext2D, quality: number): Promise<Blob> {
  context.globalCompositeOperation = "destination-over";
  context.fillStyle = "#ffffff";
  context.fillRect(0, 0, canvas.width, canvas.height);
  return toBlob(canvas, "image/jpeg", quality);
}

function toBlob(canvas: HTMLCanvasElement, type: string, quality: number): Promise<Blob> {
  return new Promise((resolve, reject) => {
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new Error(UNREADABLE_IMAGE_MESSAGE))), type, quality);
  });
}
