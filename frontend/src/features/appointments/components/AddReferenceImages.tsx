import { useEffect, useRef, useState } from "react";
import { useLocation } from "react-router-dom";
import { CheckCircle2, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useCategorizedImageUpload } from "@/shared/hooks/useCategorizedImageUpload";
import { useAddMyAppointmentImagesMutation, usePresignMyAppointmentImageMutation } from "../appointmentsApi";
import { UPLOAD_SIZE_HINT } from "@/shared/uploads/uploadLimits";
import { AppointmentAttachmentCategory } from "../appointment.types";
import { MAX_IMAGES_PER_CATEGORY, REFERENCE_IMAGES_ANCHOR } from "../appointmentImages";
import { CategorizedImagesField } from "./CategorizedImagesField";

type Outcome =
  | { kind: "added"; count: number }
  | { kind: "failed"; message: string }
  | null;

/**
 * PB1: the client adds reference images to their own upcoming appointment, after booking.
 *
 * Two steps, as when booking: each picked image uploads straight away (progress, Retry and Remove per image), and
 * nothing is attached until "Add to appointment" is pressed, so an image picked by mistake can be removed first.
 * The server decides where the files go and re-checks everything (whose appointment it is, the limit, the folder).
 *
 * The readiness checklist and the reminder email link to this block (`#reference-images`); arriving with that
 * fragment scrolls here and puts focus on the picker.
 */
export function AddReferenceImages({ appointmentId, existingCount }: { appointmentId: string; existingCount: number }) {
  const [presign] = usePresignMyAppointmentImageMutation();
  const [attach, { isLoading: saving }] = useAddMyAppointmentImagesMutation();
  const [outcome, setOutcome] = useState<Outcome>(null);
  const room = Math.max(MAX_IMAGES_PER_CATEGORY - existingCount, 0);

  async function upload(file: File): Promise<string | null> {
    try {
      const result = await presign({ id: appointmentId, contentType: file.type, sizeBytes: file.size });
      if ("error" in result || !result.data) return null;
      const put = await fetch(result.data.uploadUrl, {
        method: "PUT",
        body: file,
        headers: { "Content-Type": file.type },
      });
      return put.ok ? result.data.publicUrl : null;
    } catch {
      return null;
    }
  }

  const { images, error, pick, retry, remove, clear, uploading, doneUrls } =
    useCategorizedImageUpload({ maxImages: room, upload });
  const ready = doneUrls();

  async function confirm() {
    setOutcome(null);
    try {
      await attach({ id: appointmentId, urls: ready }).unwrap();
      clear();
      setOutcome({ kind: "added", count: ready.length });
    } catch (err) {
      setOutcome({
        kind: "failed",
        message: extractErrorMessage(err, "The images couldn't be added. Check your connection and try again."),
      });
    }
  }

  // Arriving from the checklist or the reminder email. The key changes on every navigation, so pressing the
  // checklist link a second time comes back here too.
  const { hash, key } = useLocation();
  const blockRef = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (hash !== `#${REFERENCE_IMAGES_ANCHOR}`) return;
    const block = blockRef.current;
    if (!block) return;
    // jsdom has no scrollIntoView; a real browser always does.
    if (typeof block.scrollIntoView === "function") {
      const reduceMotion = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
      block.scrollIntoView({ block: "center", behavior: reduceMotion ? "auto" : "smooth" });
    }
    (block.querySelector<HTMLElement>("button:not(:disabled)") ?? block).focus({ preventScroll: true });
  }, [hash, key]);

  return (
    <div
      id={REFERENCE_IMAGES_ANCHOR}
      ref={blockRef}
      tabIndex={-1}
      className="space-y-2 scroll-mt-20 focus-visible:outline-hidden"
      data-tour="client-appointment-add-images"
    >
      {room === 0 ? (
        <p className="text-sm text-muted-foreground">
          This appointment has {MAX_IMAGES_PER_CATEGORY} reference images, which is the most it can have.
        </p>
      ) : (
        <>
          <CategorizedImagesField
            category={AppointmentAttachmentCategory.Reference}
            label="Add reference images"
            purpose="Show your artist what you have in mind. The studio is told when you add images."
            action="Choose images"
            helperText={`JPEG, PNG or WebP, ${UPLOAD_SIZE_HINT}, ${room} more at most`}
            required={false}
            max={room}
            images={images}
            error={error}
            onPick={(files) => { setOutcome(null); void pick(files); }}
            onRetry={(id) => void retry(id)}
            onRemove={remove}
            disabled={saving}
          />
          {images.length > 0 && (
            <div className="flex flex-wrap items-center gap-2">
              <Button type="button" onClick={() => void confirm()} disabled={saving || uploading || ready.length === 0}>
                {saving && <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />}
                {saving ? "Adding…" : "Add to appointment"}
              </Button>
              <p className="text-xs text-muted-foreground" aria-live="polite">
                {uploading
                  ? "Uploading…"
                  : ready.length === 0
                    ? "No image is ready yet."
                    : `${ready.length} ${ready.length === 1 ? "image" : "images"} ready. Nothing is added until you press the button.`}
              </p>
            </div>
          )}
        </>
      )}
      {outcome?.kind === "added" && (
        <p role="status" className="flex items-center gap-1.5 text-sm text-success-text">
          <CheckCircle2 className="h-4 w-4" aria-hidden="true" />
          {outcome.count === 1 ? "1 image added." : `${outcome.count} images added.`} The studio has been told.
        </p>
      )}
      {outcome?.kind === "failed" && (
        <p role="alert" className="text-sm text-destructive-text">{outcome.message}</p>
      )}
    </div>
  );
}
