import { useEffect, useRef, useState } from "react";
import { useAppDispatch } from "@/app/hooks";
import { apiErrorBody } from "@/shared/utils/apiError";
import { forgetUpload, letGoOfPictures, MAX_REQUEST_PICTURES, uploadPictures } from "./supportPictures";
import { usePictureAdder, type PictureAdder } from "./usePictureAdder";

interface RequestPicture {
  url: string;
  /** "Send this picture with my request". */
  isTicked: boolean;
}

export interface RequestPicturesState {
  pictures: RequestPicture[];
  adder: PictureAdder;
  /** As many are ticked as may go with one request. */
  isFull: boolean;
  add: (url: string) => void;
  tick: (url: string, isTicked: boolean) => void;
  /**
   * Sends a request with the ticked pictures. A chat and its pictures are deleted after 7 days, and that must not keep the
   * request from being sent: what isn't found any more is left out (the chat) or uploaded again (a picture), once.
   */
  sendWith: <T>(conversationId: string | null, send: (conversationId: string | null, screenshotIds: string[]) => Promise<T>) => Promise<T>;
}

/** @param fromChat Pictures from the chat. They aren't ticked: they were shown to the assistant, not to a person. */
export function useRequestPictures(isOn: boolean, fromChat: string[]): RequestPicturesState {
  const dispatch = useAppDispatch();
  const [pictures, setPictures] = useState<RequestPicture[]>(
    () => (isOn ? fromChat.slice(-MAX_REQUEST_PICTURES).map((url) => ({ url, isTicked: false })) : []),
  );
  const ticked: string[] = pictures.filter((p) => p.isTicked).map((p) => p.url);
  const isFull: boolean = ticked.length >= MAX_REQUEST_PICTURES;
  const adder = usePictureAdder(isOn, isFull ? `Up to ${MAX_REQUEST_PICTURES} pictures go with one request.` : null);

  // The chat's own stay with the chat.
  const added = useRef<string[]>([]);
  useEffect(() => () => letGoOfPictures(added.current), []);

  return {
    pictures, adder, isFull,
    add: (url) => {
      added.current = [...added.current, url];
      setPictures((before) => [...before, { url, isTicked: true }]);
    },
    tick: (url, isTicked) => setPictures((before) => before.map((p) => (p.url === url ? { ...p, isTicked } : p))),
    sendWith: async (conversationId, send) => {
      try {
        return await send(conversationId, await dispatch(uploadPictures(ticked)));
      } catch (error) {
        if ((conversationId === null && ticked.length === 0) || apiErrorBody(error)?.status !== 404) throw error;
        ticked.forEach(forgetUpload);
        return send(null, await dispatch(uploadPictures(ticked)));
      }
    },
  };
}
