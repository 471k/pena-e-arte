import type { Page } from "@playwright/test";

/** A picture drawn for a test by the browser itself: the left half red, the right half blue, or a disc on nothing. */
export async function drawPicture(page: Page, type: "image/jpeg" | "image/png", width: number, height: number, seeThrough = false): Promise<Buffer> {
  const bytes = await page.evaluate(async ([mime, w, h, disc]) => {
    const canvas = document.createElement("canvas");
    canvas.width = w;
    canvas.height = h;
    const context = canvas.getContext("2d")!;
    if (disc) {
      context.beginPath();
      context.arc(w / 2, h / 2, w / 4, 0, Math.PI * 2);
      context.fill();
    } else {
      context.fillStyle = "#ff0000";
      context.fillRect(0, 0, w / 2, h);
      context.fillStyle = "#0000ff";
      context.fillRect(w / 2, 0, w / 2, h);
    }
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, mime, 0.9));
    return Array.from(new Uint8Array(await blob!.arrayBuffer()));
  }, [type, width, height, seeThrough] as const);
  return Buffer.from(bytes);
}

/** Puts an Exif segment into a JPEG, as a phone does: "turn me a quarter to the right" (orientation 6) and a GPS
 *  latitude. Made up for the tests; no real photo is stored in this repository. */
export function withPhoneDetails(jpeg: Buffer): Buffer {
  const tiff = Buffer.alloc(92);
  tiff.write("II*\0", 0, "latin1");            // little-endian TIFF
  tiff.writeUInt32LE(8, 4);                    // the first directory starts at 8
  tiff.writeUInt16LE(2, 8);                    // with two entries
  entry(10, 0x0112, 3, 1, 6);                  // Orientation = 6
  entry(22, 0x8825, 4, 1, 38);                 // the GPS directory is at 38
  tiff.writeUInt16LE(2, 38);
  entry(40, 0x0001, 2, 2, 0x4e);               // GPSLatitudeRef = "N"
  entry(52, 0x0002, 5, 3, 68);                 // GPSLatitude: three fractions at 68
  [10, 1, 20, 1, 30, 1].forEach((n, i) => tiff.writeUInt32LE(n, 68 + i * 4));
  const exif = Buffer.concat([Buffer.from("Exif\0\0", "latin1"), tiff]);
  const head = Buffer.from([0xff, 0xe1, 0, 0]);
  head.writeUInt16BE(exif.length + 2, 2);
  return Buffer.concat([jpeg.subarray(0, 2), head, exif, jpeg.subarray(2)]);

  function entry(at: number, tag: number, type: number, count: number, value: number) {
    tiff.writeUInt16LE(tag, at);
    tiff.writeUInt16LE(type, at + 2);
    tiff.writeUInt32LE(count, at + 4);
    tiff.writeUInt32LE(value, at + 8);
  }
}

export interface ReadPicture { width: number; height: number; topLeft: number[]; bottomLeft: number[] }

/** Opens the picture and reads its size and two of its corners (red, green, blue, alpha). */
export async function readPicture(page: Page, bytes: Buffer, type: string): Promise<ReadPicture> {
  return page.evaluate(async ([data, mime]) => {
    const bitmap = await createImageBitmap(new Blob([new Uint8Array(data)], { type: mime }));
    const canvas = document.createElement("canvas");
    canvas.width = bitmap.width;
    canvas.height = bitmap.height;
    const context = canvas.getContext("2d")!;
    context.drawImage(bitmap, 0, 0);
    const corner = (y: number) => Array.from(context.getImageData(4, y, 1, 1).data);
    return { width: bitmap.width, height: bitmap.height, topLeft: corner(4), bottomLeft: corner(bitmap.height - 5) };
  }, [Array.from(bytes), type] as const);
}
