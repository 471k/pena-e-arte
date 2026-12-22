import { ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";

export const UNREADABLE_IMAGE_MESSAGE = "We couldn’t read this picture. Try a JPEG, PNG or WebP.";

export interface PrepareImageOptions {
  /** The longest side of the result, in pixels. A smaller picture is never enlarged. */
  maxEdge: number;
  /** 0 to 1, for JPEG and WebP. PNG has no quality setting. */
  quality: number;
  /** A PNG stays a PNG, so see-through parts survive (a logo). Without it a PNG becomes a JPEG on white. */
  keepTransparency: boolean;
}

/**
 * Makes a picture ready for a public page, in the browser, before it is uploaded: small enough to open quickly, and
 * without the details hidden in the file, such as where a phone took it. The picture is ALWAYS drawn again, even when it
 * is small already, because drawing it again is what leaves those details behind.
 *
 * Throws an Error with UNREADABLE_IMAGE_MESSAGE when the picture can't be read or written. A caller must never fall
 * back to the file as it was picked.
 */
export async function prepareImage(file: File, { maxEdge, quality, keepTransparency }: PrepareImageOptions): Promise<File> {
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

    const wanted = file.type === "image/png" && !keepTransparency ? "image/jpeg" : file.type;
    let blob = wanted === "image/jpeg" ? await asJpeg(canvas, context, quality) : await toBlob(canvas, wanted, quality);
    // A browser that can't write WebP (Safari) answers with a PNG. That keeps a logo's see-through parts, but a photo
    // as a PNG can be larger than the file it came from.
    if (blob.type !== wanted && !keepTransparency) blob = await asJpeg(canvas, context, quality);

    return new File([blob], `picture.${ACCEPTED_IMAGE_TYPES[blob.type]}`, { type: blob.type });
  } finally {
    bitmap.close();
  }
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
