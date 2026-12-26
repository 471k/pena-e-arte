import type { ReactElement } from "react";
import type { RequestPicturesState } from "../useRequestPictures";
import { AddPictureButton, PictureProblem } from "./AddPicture";

/** The pictures that may go with a request to a person. Each one goes only with its box ticked. */
export function RequestPictures({ state, disabled }: { state: RequestPicturesState; disabled: boolean }): ReactElement | null {
  const { pictures, adder, tick, isFull } = state;
  return (
    <div className="space-y-2">
      {pictures.map(({ url, isTicked }) => (
        <label key={url} className="flex min-h-10 items-center gap-3 text-sm">
          <input
            type="checkbox" className="size-4 shrink-0" checked={isTicked} disabled={disabled || (isFull && !isTicked)}
            onChange={(e) => tick(url, e.target.checked)}
          />
          <img src={url} alt="" className="size-[64px] shrink-0 rounded-md border border-input bg-background object-contain" />
          <span className="min-w-0">
            Send this picture with my request
            <span className="block text-xs text-muted-foreground">It&apos;s kept for 12 months after the request is closed.</span>
          </span>
        </label>
      ))}
      <AddPictureButton adder={adder} disabled={disabled || isFull} />
      <PictureProblem adder={adder} />
    </div>
  );
}
