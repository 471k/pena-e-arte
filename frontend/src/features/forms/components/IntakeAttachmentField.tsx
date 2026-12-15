import { useRef, useState } from "react";
import { FileCheck2, Paperclip } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Label } from "@/shared/components/ui/label";
import type { UsePresignedUploadResult } from "@/shared/hooks/usePresignedUpload";
import { FILE_TOO_LARGE_MESSAGE, MAX_UPLOAD_MB, isTooLarge } from "@/shared/uploads/uploadLimits";
import { generateUuid } from "@/shared/utils/uuid";

// RUN12: one photo or PDF with an intake form, in place of a box for pasting an address. The types are the ones the
// upload endpoint takes (GetPresignedUploadUrlValidator.cs); the picker, the check and the extension come from this list.
const ACCEPTED_TYPES: Record<string, string> = {
  "image/jpeg":      "jpg",
  "image/png":       "png",
  "image/webp":      "webp",
  "application/pdf": "pdf",
};
const ACCEPT_ATTRIBUTE = Object.keys(ACCEPTED_TYPES).join(",");

export const INTAKE_ATTACHMENT_LABEL = "Attachment (optional)";
export const INTAKE_ATTACHMENT_BUTTON = "Add a photo or PDF";
export const INTAKE_ATTACHMENT_HINT = `JPG, PNG, WEBP or PDF, up to ${MAX_UPLOAD_MB} MB.`;
export const INTAKE_ATTACHMENT_WRONG_TYPE = "Only JPG, PNG, WEBP or PDF files can be added.";
/** Submit's reason while a file is still uploading. */
export const INTAKE_ATTACHMENT_WAIT = "Wait until the attachment has finished uploading.";

interface IntakeAttachmentFieldProps {
  /** The button's id: the form's error summary moves focus here. */
  id:              string;
  /** The stored reference the upload returned, or "" for none. */
  value:           string;
  onChange:        (value: string) => void;
  /** Owned by the page, so its Submit can wait while a file is uploading. */
  uploader:        UsePresignedUploadResult;
  /** One per page visit: the files of one form share a folder, as feedback attachments do. */
  uploadSessionId: string;
  disabled:        boolean;
}

/**
 * The file goes to {studioId}/intake/pending/{session}/{name}: every folder but portfolio is private (RUN10), so the
 * value is a private reference that the studio opens through a signed link. "Remove" clears the value and leaves the
 * object, as feedback does; the orphan sweep reports it.
 */
export function IntakeAttachmentField({ id, value, onChange, uploader, uploadSessionId, disabled }: IntakeAttachmentFieldProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const addButtonRef = useRef<HTMLButtonElement>(null);
  const [fileName, setFileName] = useState<string | null>(null);
  const [pickError, setPickError] = useState<string | null>(null);

  const error = pickError ?? uploader.uploadError;
  // Derived, not synced: a form reset clears the value, and the field is idle again.
  const added = value !== "" && fileName !== null;
  const labelId = `${id}-label`;
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const describedBy = error ? `${hintId} ${errorId}` : hintId;

  async function handlePick(files: FileList | null) {
    const file = files?.[0];
    if (!file) return;
    setPickError(null);
    uploader.clearError();

    const ext = ACCEPTED_TYPES[file.type];
    if (!ext) {
      setPickError(INTAKE_ATTACHMENT_WRONG_TYPE);
      return;
    }
    // Said before anything is sent; the server refuses the same file (422) if this is ever skipped.
    if (isTooLarge(file)) {
      setPickError(FILE_TOO_LARGE_MESSAGE);
      return;
    }

    const objectKey = `intake/pending/${uploadSessionId}/${Date.now()}-${generateUuid()}.${ext}`;
    const stored = await uploader.upload(file, objectKey);
    if (stored) {
      setFileName(file.name);
      onChange(stored);
    }
  }

  function remove() {
    setFileName(null);
    setPickError(null);
    uploader.clearError();
    onChange("");
    // The Remove button goes away; keep the keyboard on the field.
    requestAnimationFrame(() => addButtonRef.current?.focus());
  }

  return (
    // The label names the group, not the button: a <label for> would replace the button's own words as its name.
    <div role="group" aria-labelledby={labelId} className="space-y-1.5">
      <Label id={labelId}>{INTAKE_ATTACHMENT_LABEL}</Label>
      {added ? (
        <div className="flex items-center gap-2 rounded-md border border-border/40 bg-muted/30 px-3 py-2">
          <FileCheck2 className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
          <span className="text-sm truncate flex-1">{fileName}</span>
          <Button
            id={id}
            type="button"
            variant="ghost"
            size="sm"
            disabled={disabled}
            onClick={remove}
            aria-label={`Remove ${fileName}`}
          >
            Remove
          </Button>
        </div>
      ) : (
        <Button
          ref={addButtonRef}
          id={id}
          type="button"
          variant="outline"
          size="sm"
          className="gap-1.5"
          disabled={disabled}
          // Busy, not disabled: the button keeps focus while the file uploads and ignores further clicks.
          loading={uploader.isUploading}
          aria-describedby={describedBy}
          aria-invalid={error ? true : undefined}
          onClick={() => inputRef.current?.click()}
        >
          {uploader.isUploading ? (
            "Uploading…"
          ) : (
            <>
              <Paperclip className="h-4 w-4" aria-hidden="true" />
              {INTAKE_ATTACHMENT_BUTTON}
            </>
          )}
        </Button>
      )}
      <input
        ref={inputRef}
        type="file"
        accept={ACCEPT_ATTRIBUTE}
        className="sr-only"
        tabIndex={-1}
        aria-hidden="true"
        data-testid="intake-attachment-input"
        onChange={(e) => { void handlePick(e.target.files); e.target.value = ""; }}
      />
      <p id={hintId} className="text-xs text-muted-foreground">{INTAKE_ATTACHMENT_HINT}</p>
      {error && (
        <p id={errorId} role="alert" className="text-xs text-destructive-text">{error}</p>
      )}
      <span className="sr-only" aria-live="polite">
        {uploader.isUploading ? "Uploading…" : added ? `${fileName} added` : ""}
      </span>
    </div>
  );
}
