import { useEffect, useRef, useState } from "react";
import { UNREADABLE_IMAGE_MESSAGE } from "@/shared/uploads/prepareImage";
import { MAX_PHOTOS } from "./messageLimits";
import { choosePhoto, letGoOfPhotos, type ChosenPhoto } from "./messagePhotos";

/** The photos picked for the message being written. Nothing is uploaded until it is sent. */
export function useChosenPhotos() {
  const [photos, setPhotos] = useState<ChosenPhoto[]>([]);
  const [preparing, setPreparing] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Leaving the conversation leaves the draft, and its files with it.
  const latest = useRef(photos);
  const left = useRef(false);
  useEffect(() => { latest.current = photos; });
  useEffect(() => {
    left.current = false;
    return () => { left.current = true; letGoOfPhotos(latest.current); };
  }, []);

  async function add(picked: File[]): Promise<void> {
    if (picked.length === 0 || preparing) return;
    const room = MAX_PHOTOS - photos.length;
    setError(picked.length > room ? `You can send up to ${MAX_PHOTOS} photos at a time.` : null);
    setPreparing(true);
    // One after the other: a phone's photo is large while it is open.
    for (const file of picked.slice(0, room)) {
      try {
        const photo = await choosePhoto(file);
        if (left.current) { letGoOfPhotos([photo]); return; }
        setPhotos((chosen) => [...chosen, photo]);
      } catch (e) {
        setError(e instanceof Error ? e.message : UNREADABLE_IMAGE_MESSAGE);
      }
    }
    setPreparing(false);
  }

  function remove(photo: ChosenPhoto): void {
    letGoOfPhotos([photo]);
    setPhotos((chosen) => chosen.filter((p) => p !== photo));
    setError(null);
  }

  /** They belong to the message now. */
  function handOver(): ChosenPhoto[] {
    setPhotos([]);
    setError(null);
    return photos;
  }

  return { photos, preparing, error, add, remove, handOver };
}
