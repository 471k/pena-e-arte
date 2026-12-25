import type { AppDispatch, RootState } from "@/app/store";
import { prepareImage, type PictureArea } from "@/shared/uploads/prepareImage";
import { hasAcceptedCookieNotice } from "@/shared/utils/cookieNotice";
import { supportApi } from "./supportApi";
import { keepSupportSession, keepSupportSessionForThisPage, readSupportSession } from "./supportSession";

/** At most this many go with one request (SupportScreenshots.MaxPerRequest). */
export const MAX_REQUEST_PICTURES = 3;

/** Large enough to read small text in a screenshot. */
const LONGEST_SIDE = 2000;
const QUALITY = 0.9;
/** A slow connection takes a while; one that hangs must not keep the question for ever. */
const UPLOAD_TIMEOUT_MS = 120_000;

interface CoveredPicture {
  file: File;
  /** Its number on the server, once it is there. */
  id: string | null;
}

/**
 * Pictures as they may be sent, by the address of their preview. The store holds that address only, because it takes plain
 * data. The picture as it was picked never gets here: only the editor sees it.
 */
const pictures = new Map<string, CoveredPicture>();

/** Draws the picture again with its covers in it, without what a camera hides in a file. Throws an Error to show. */
export async function coverPicture(file: File, covers: PictureArea[]): Promise<string> {
  const covered: File = await prepareImage(file, { maxEdge: LONGEST_SIDE, quality: QUALITY, keepTransparency: "never", covers });
  const url: string = URL.createObjectURL(covered);
  pictures.set(url, { file: covered, id: null });
  return url;
}

export function letGoOfPictures(urls: string[]): void {
  for (const url of urls) {
    if (pictures.delete(url)) URL.revokeObjectURL(url);
  }
}

/** The server doesn't take that number any more (used or expired), so the next try uploads it again. */
export function forgetUpload(url: string): void {
  const picture = pictures.get(url);
  if (picture) picture.id = null;
}

/** Uploads a covered picture, once, and gives its number. Throws when it can't. */
export function uploadPicture(url: string) {
  return async (dispatch: AppDispatch, getState: () => RootState): Promise<string> => {
    const picture = pictures.get(url);
    if (!picture) throw new Error("The picture is gone.");
    if (picture.id !== null) return picture.id;

    const { file } = picture;
    const guest: boolean = getState().auth.role === null;
    const upload = await dispatch(supportApi.endpoints.presignSupportPicture.initiate(
      { guest, sessionToken: guest ? readSupportSession() : null, contentType: file.type, sizeBytes: file.size }, { track: false },
    )).unwrap();
    if (upload.sessionToken) (hasAcceptedCookieNotice() ? keepSupportSession : keepSupportSessionForThisPage)(upload.sessionToken);
    const put: Response = await fetch(upload.uploadUrl, {
      method: "PUT", body: file, headers: { "Content-Type": file.type }, signal: AbortSignal.timeout(UPLOAD_TIMEOUT_MS),
    });
    if (!put.ok) throw new Error("The picture wasn't stored.");
    picture.id = upload.id;
    return upload.id;
  };
}

/** One after the other: a visitor's first one starts the session that the next ones belong to. */
export function uploadPictures(urls: string[]) {
  return async (dispatch: AppDispatch): Promise<string[]> => {
    const ids: string[] = [];
    for (const url of urls) ids.push(await dispatch(uploadPicture(url)));
    return ids;
  };
}
