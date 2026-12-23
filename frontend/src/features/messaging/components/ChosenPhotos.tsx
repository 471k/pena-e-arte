import type { ChosenPhoto } from "../messagePhotos";

/** The photos of the message being written, above its box. One row that scrolls sideways, so the box keeps its place. */
export function ChosenPhotos({ photos, onRemove }: { photos: ChosenPhoto[]; onRemove: (photo: ChosenPhoto) => void }) {
  return (
    <ul aria-label="Photos to send" className="flex gap-2 overflow-x-auto p-1">
      {photos.map((photo, i) => (
        <li key={photo.url} className="w-16 shrink-0 text-center">
          <img src={photo.url} alt={`Photo ${i + 1}`} className="h-16 w-16 rounded-md object-cover" />
          <button
            type="button"
            aria-label={`Remove photo ${i + 1}`}
            className="min-h-6 w-full rounded-sm text-xs underline underline-offset-2 focus-visible:outline-hidden
                       focus-visible:ring-2 focus-visible:ring-ring pointer-coarse:min-h-11"
            onClick={() => onRemove(photo)}
          >
            Remove
          </button>
        </li>
      ))}
    </ul>
  );
}
