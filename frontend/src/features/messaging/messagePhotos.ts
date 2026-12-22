import { prepareImage, UNREADABLE_IMAGE_MESSAGE, type PrepareImageOptions } from "@/shared/uploads/prepareImage";
import { FILE_TOO_LARGE_MESSAGE, isTooLarge } from "@/shared/uploads/uploadLimits";

/** A picked photo that hasn't been sent. `url` is its preview, and what finds the file again. */
export interface ChosenPhoto {
  url:    string;
  width:  number;
  height: number;
}

/** Drawn again before it leaves the browser, so what a phone hides in a picture, such as the place, stays behind. */
const MESSAGE_PHOTO: PrepareImageOptions = { maxEdge: 2048, quality: 0.85, keepTransparency: "never" };

/** The files themselves: the store holds only plain data. Emptied by whoever lets go of a photo. */
const files = new Map<string, File>();

/** Throws an Error with what to tell the person. */
export async function choosePhoto(file: File): Promise<ChosenPhoto> {
  if (isTooLarge(file)) throw new Error(FILE_TOO_LARGE_MESSAGE);
  const small = await prepareImage(file, MESSAGE_PHOTO);
  let size: ImageBitmap;
  try {
    size = await createImageBitmap(small);
  } catch {
    throw new Error(UNREADABLE_IMAGE_MESSAGE);
  }
  const { width, height } = size;
  size.close();
  const url = URL.createObjectURL(small);
  files.set(url, small);
  return { url, width, height };
}

export const fileOf = (photo: ChosenPhoto): File | undefined => files.get(photo.url);

export function letGoOfPhotos(photos: ChosenPhoto[]): void {
  for (const { url } of photos) {
    if (files.delete(url)) URL.revokeObjectURL(url);
  }
}

/** What stands in for the text of a message that has none. */
export const photoWords = (count: number): string => (count === 1 ? "Photo" : `${count} photos`);
