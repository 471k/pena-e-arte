/**
 * Saves a QR code the studios API fetched as a blob URL (`getStudioQrCode`). Shared by Studio Settings' QR card and the
 * owner home's "Share your booking page" step (OWNER-DASHBOARD D2), so both download the same file the same way.
 */
export function qrCodeFileName(slug: string, format: "png" | "svg"): string {
  return `${slug}-qr.${format}`;
}

export function saveQrCode(blobUrl: string, slug: string, format: "png" | "svg"): void {
  const anchor = document.createElement("a");
  anchor.href = blobUrl;
  anchor.download = qrCodeFileName(slug, format);
  anchor.click();
}
