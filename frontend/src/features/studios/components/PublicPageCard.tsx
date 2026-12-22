import { useEffect, useRef, useState, type ChangeEvent } from "react";
import { ExternalLink, Loader2, RotateCw } from "lucide-react";
import { toast } from "sonner";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Button } from "@/shared/components/ui/button";
import { FieldHint } from "@/shared/components/ui/field-hint";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Textarea } from "@/shared/components/ui/textarea";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";
import { useEditBuffer } from "@/shared/hooks/useEditBuffer";
import { usePresignedUpload } from "@/shared/hooks/usePresignedUpload";
import { prepareImage, UNREADABLE_IMAGE_MESSAGE, type PrepareImageOptions } from "@/shared/uploads/prepareImage";
import { FILE_TOO_LARGE_MESSAGE, isTooLarge, MAX_UPLOAD_MB } from "@/shared/uploads/uploadLimits";
import { cn } from "@/shared/utils/cn";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useGetStudioPublicPageQuery, useUpdateStudioPublicPageMutation, type StudioPublicPage } from "../studiosApi";

const MAX_DESCRIPTION = 1000;
/** UpdateStudioPublicPageValidator's two sentences. A 422 joins every message into one string, so each is looked for. */
const DESCRIPTION_TOO_LONG = "The description can be at most 1,000 characters.";
const UPLOAD_AGAIN = "Upload the picture again.";
const SAVE_FAILED = "That didn’t save. Try again.";

const LOGO: PrepareImageOptions = { maxEdge: 512, quality: 0.85, keepTransparency: "always" };
const COVER: PrepareImageOptions = { maxEdge: 2000, quality: 0.85, keepTransparency: "never" };

interface Picture {
  /** The stored picture's address, or null for none. Set as soon as a picked file is uploaded. */
  url: string | null;
  /** Picked, made smaller, and not uploaded yet. */
  file: File | null;
  /** A local address for the picked file. */
  preview: string | null;
}

interface PublicPageForm {
  description: string;
  logo:        Picture;
  cover:       Picture;
}

const stored = (url: string | null): Picture => ({ url, file: null, preview: null });

const toForm = (page: StudioPublicPage): PublicPageForm => ({
  description: page.description ?? "",
  logo:        stored(page.logoUrl),
  cover:       stored(page.coverImageUrl),
});

const describedBy = (...ids: (string | false | undefined)[]): string => ids.filter(Boolean).join(" ");

interface FieldErrors { description?: string; logo?: string; cover?: string }

/**
 * The logo, cover photo and description on the studio's public page (STUDIO-PAGE, 22 Dec 2026). A picked picture is only
 * shown here until Save, so a changed mind leaves no file behind.
 */
export function PublicPageCard() {
  const { currentData, isLoading, isError, refetch } = useGetStudioPublicPageQuery();
  const [save, { isLoading: saving }] = useUpdateStudioPublicPageMutation();
  const loaded = !isError && typeof currentData?.slug === "string" ? currentData : undefined;
  const [form, setForm, reset] = useEditBuffer(loaded, loaded && "public-page", toForm);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [preparing, setPreparing] = useState(false);
  const logoUpload = usePresignedUpload();
  const coverUpload = usePresignedUpload();
  const uploading = logoUpload.isUploading || coverUpload.isUploading;
  const busy = saving || uploading || preparing;

  function setPicture(field: "logo" | "cover", picture: Picture) {
    setForm((prev) => prev && { ...prev, [field]: picture });
    setErrors((prev) => ({ ...prev, [field]: undefined }));
    (field === "logo" ? logoUpload : coverUpload).clearError();
  }

  async function pick(field: "logo" | "cover", file: File) {
    setErrors((prev) => ({ ...prev, [field]: undefined }));
    if (isTooLarge(file)) {
      setErrors((prev) => ({ ...prev, [field]: FILE_TOO_LARGE_MESSAGE }));
      return;
    }
    setPreparing(true);
    try {
      const small = await prepareImage(file, field === "logo" ? LOGO : COVER);
      setPicture(field, { url: null, file: small, preview: URL.createObjectURL(small) });
    } catch {
      setErrors((prev) => ({ ...prev, [field]: UNREADABLE_IMAGE_MESSAGE }));
    } finally {
      setPreparing(false);
    }
  }

  /** The address to save: a picked file is uploaded first. Undefined when the upload was refused (the hook says why). */
  async function addressOf(field: "logo" | "cover", picture: Picture): Promise<string | null | undefined> {
    if (!picture.file) return picture.url;
    const { upload } = field === "logo" ? logoUpload : coverUpload;
    const url = await upload(picture.file, `portfolio/studio/${field}`);
    if (url === null) return undefined;
    // Kept, so a save that fails after this doesn't upload the same picture twice.
    setForm((prev) => prev && { ...prev, [field]: { ...picture, url, file: null } });
    return url;
  }

  async function handleSave() {
    if (!form || busy) return;
    if (form.description.length > MAX_DESCRIPTION) {
      setErrors({ description: DESCRIPTION_TOO_LONG });
      return;
    }
    setErrors({});
    const [logoUrl, coverImageUrl] = await Promise.all([addressOf("logo", form.logo), addressOf("cover", form.cover)]);
    if (logoUrl === undefined || coverImageUrl === undefined) return;
    try {
      reset(await save({ description: form.description, logoUrl, coverImageUrl }).unwrap());
      toast.success("Saved");
    } catch (err) {
      const message = extractErrorMessage(err, SAVE_FAILED);
      const refused: FieldErrors = {};
      if (message.includes(DESCRIPTION_TOO_LONG)) refused.description = DESCRIPTION_TOO_LONG;
      if (message.includes(UPLOAD_AGAIN)) {
        // Only a picture picked here can be refused: the server always accepts the one it already has.
        if (logoUrl && logoUrl !== currentData?.logoUrl) refused.logo = UPLOAD_AGAIN;
        if (coverImageUrl && coverImageUrl !== currentData?.coverImageUrl) refused.cover = UPLOAD_AGAIN;
      }
      setErrors(refused);
      if (Object.keys(refused).length === 0) toast.error(message);
    }
  }

  const tooLong = form !== null && form.description.length > MAX_DESCRIPTION;
  const descriptionError = errors.description ?? (tooLong ? DESCRIPTION_TOO_LONG : undefined);

  return (
    <Card data-testid="public-page-card">
      <CardHeader>
        <CardTitle className="text-base">Public page</CardTitle>
      </CardHeader>
      <CardContent className="space-y-6">
        {isLoading ? (
          <div className="space-y-4" data-testid="public-page-skeleton">
            <Skeleton className="h-20 w-20" />
            <Skeleton className="h-32 w-full" />
            <Skeleton className="h-24 w-full" />
          </div>
        ) : !loaded || form === null ? (
          <div role="alert" className="flex flex-wrap items-center gap-2 text-sm">
            <p className="text-destructive-text">Couldn&apos;t load your public page&apos;s settings.</p>
            <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => void refetch()}>
              <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
              Try again
            </Button>
          </div>
        ) : (
          <>
            <PictureField
              title="Logo"
              hint={`Shown next to your studio’s name. JPEG, PNG or WebP, up to ${MAX_UPLOAD_MB} MB.`}
              picture={form.logo}
              // White behind it, as on the page itself: a black logo with a see-through background must stay visible.
              imageClassName="size-20 bg-white object-contain"
              error={errors.logo ?? logoUpload.uploadError ?? undefined}
              busy={busy}
              onPick={(file) => void pick("logo", file)}
              onRemove={() => setPicture("logo", stored(null))}
            />
            <PictureField
              title="Cover photo"
              hint={`The wide photo behind your studio’s name. JPEG, PNG or WebP, up to ${MAX_UPLOAD_MB} MB. It also shows on your Discover card, your booking widget and shared links.`}
              picture={form.cover}
              imageClassName="aspect-[3/1] w-full max-w-lg object-cover"
              error={errors.cover ?? coverUpload.uploadError ?? undefined}
              busy={busy}
              onPick={(file) => void pick("cover", file)}
              onRemove={() => setPicture("cover", stored(null))}
            />
            <div className="space-y-1.5">
              <Label htmlFor="public-page-description">Description</Label>
              <Textarea
                id="public-page-description"
                rows={5}
                value={form.description}
                onChange={(e) => {
                  const description = e.target.value;
                  setForm((prev) => prev && { ...prev, description });
                  setErrors((prev) => ({ ...prev, description: undefined }));
                }}
                aria-invalid={descriptionError ? true : undefined}
                aria-describedby={describedBy(
                  "public-page-description-hint", "public-page-description-count",
                  descriptionError && "public-page-description-error",
                )}
              />
              <FieldHint id="public-page-description-hint">
                Your style, how you handle custom pieces and walk-ins, the languages you speak.
              </FieldHint>
              <FieldHint id="public-page-description-count" className="tabular-nums">
                {form.description.length.toLocaleString("en")} of {MAX_DESCRIPTION.toLocaleString("en")} characters
              </FieldHint>
              {descriptionError && (
                <p id="public-page-description-error" role="alert" className="text-xs text-destructive-text">{descriptionError}</p>
              )}
            </div>
            <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
              <SubscriptionGatedButton type="button" className="gap-2" disabled={busy} onClick={() => void handleSave()}>
                {(saving || uploading) && <Loader2 className="h-3.5 w-3.5 animate-spin" aria-hidden="true" />}
                Save
              </SubscriptionGatedButton>
              <a
                href={`/s/${loaded.slug}`}
                target="_blank"
                rel="noreferrer"
                className="inline-flex min-h-10 items-center gap-1.5 rounded-sm text-sm text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
              >
                <ExternalLink className="h-3.5 w-3.5" aria-hidden="true" />
                <span>View your page <span className="sr-only">(opens in a new tab)</span></span>
              </a>
            </div>
          </>
        )}
      </CardContent>
    </Card>
  );
}

interface PictureFieldProps {
  title:          "Logo" | "Cover photo";
  hint:           string;
  picture:        Picture;
  imageClassName: string;
  error:          string | undefined;
  busy:           boolean;
  onPick:         (file: File) => void;
  onRemove:       () => void;
}

function PictureField({ title, hint, picture, imageClassName, error, busy, onPick, onRemove }: PictureFieldProps) {
  const inputRef = useRef<HTMLInputElement>(null);
  const pickRef = useRef<HTMLButtonElement>(null);
  const src = picture.preview ?? picture.url;
  const name = title.toLowerCase();
  const id = title === "Logo" ? "public-page-logo" : "public-page-cover";

  // A picked picture's local address is let go once another picture has taken its place, or the page closes.
  const { preview } = picture;
  useEffect(() => () => { if (preview) URL.revokeObjectURL(preview); }, [preview]);

  function handleChange(event: ChangeEvent<HTMLInputElement>) {
    const file = event.target.files?.[0];
    event.target.value = ""; // so choosing the same file again counts as a change
    if (file) onPick(file);
  }

  function handleRemove() {
    onRemove();
    pickRef.current?.focus(); // Remove goes away with the picture; the keyboard stays in this field
  }

  return (
    <div role="group" aria-labelledby={`${id}-title`} aria-describedby={describedBy(`${id}-hint`, error && `${id}-error`)} className="space-y-2">
      <p id={`${id}-title`} className="text-sm font-medium leading-none">{title}</p>
      {src && <img src={src} alt={`Your ${name}`} className={cn("rounded-lg border", imageClassName)} />}
      <input
        ref={inputRef}
        type="file"
        accept={Object.keys(ACCEPTED_IMAGE_TYPES).join(",")}
        className="hidden"
        onChange={handleChange}
        data-testid={`${id}-input`}
      />
      <div className="flex flex-wrap gap-2">
        <Button ref={pickRef} type="button" variant="outline" className="min-h-10" disabled={busy} onClick={() => inputRef.current?.click()}>
          {src ? "Replace" : "Upload"} <span className="sr-only">{name}</span>
        </Button>
        {src && (
          <Button type="button" variant="ghost" className="min-h-10" disabled={busy} onClick={handleRemove}>
            Remove <span className="sr-only">{name}</span>
          </Button>
        )}
      </div>
      <FieldHint id={`${id}-hint`}>{hint}</FieldHint>
      {error && <p id={`${id}-error`} role="alert" className="text-xs text-destructive-text">{error}</p>}
    </div>
  );
}
