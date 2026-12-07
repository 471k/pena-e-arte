// The one size limit for a file a person uploads, on every upload path. The server enforces it (UploadLimits.cs:
// the size is declared when the upload URL is asked for, refused there if too large, and signed into the URL). This
// copy exists so the person hears "too large" at once, before anything is sent. Keep the two in step.
export const MAX_UPLOAD_MB = 25;
export const MAX_UPLOAD_BYTES = MAX_UPLOAD_MB * 1024 * 1024;

/** Same sentence the server answers with (422). */
export const FILE_TOO_LARGE_MESSAGE = `This file is too large. Files can be up to ${MAX_UPLOAD_MB} MB.`;

/** For the helper text beside an upload control. */
export const UPLOAD_SIZE_HINT = `up to ${MAX_UPLOAD_MB} MB each`;

export function isTooLarge(file: { size: number }): boolean {
  return file.size > MAX_UPLOAD_BYTES;
}
