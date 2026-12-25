import { useRef, type ReactElement } from "react";
import { ImagePlus } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";
import type { PictureAdder } from "../usePictureAdder";
import { PictureEditor } from "./PictureEditor";

const LABEL = "Add a screenshot";

interface AddPictureButtonProps {
  adder: PictureAdder;
  disabled: boolean;
  /** An icon, where there is no room for words. */
  isSmall?: boolean;
}

export function AddPictureButton({ adder, disabled, isSmall = false }: AddPictureButtonProps): ReactElement {
  const input = useRef<HTMLInputElement>(null);
  return (
    <>
      <input
        ref={input} type="file" accept={Object.keys(ACCEPTED_IMAGE_TYPES).join(",")} className="hidden" aria-label={LABEL} tabIndex={-1}
        onChange={(e) => {
          adder.pick([...(e.target.files ?? [])]);
          e.target.value = ""; // so the same picture can be picked again
        }}
      />
      {isSmall ? (
        <Button type="button" variant="ghost" size="icon" className="size-[44px] shrink-0" aria-label={LABEL} title={LABEL} disabled={disabled} onClick={() => input.current?.click()}>
          <ImagePlus className="size-[20px]" aria-hidden="true" />
        </Button>
      ) : (
        <Button type="button" variant="outline" size="sm" wrapLabel className="min-h-10" disabled={disabled} onClick={() => input.current?.click()}>
          <ImagePlus className="mr-1.5 h-4 w-4 shrink-0" aria-hidden="true" />{LABEL}
        </Button>
      )}
    </>
  );
}

export function PictureProblem({ adder }: { adder: PictureAdder }): ReactElement | null {
  return adder.problem === null ? null : <p role="alert" className="text-xs text-destructive-text">{adder.problem}</p>;
}

/** Put it in the area: a second picture dropped on the open editor is then ignored, and doesn't replace the page. */
export function PictureEditorFor({ adder, onAdd }: { adder: PictureAdder; onAdd: (pictureUrl: string) => void }): ReactElement | null {
  if (!adder.picked) return null;
  return <PictureEditor picture={adder.picked} onClose={adder.close} onDone={(url) => { onAdd(url); adder.close(); }} />;
}
