import { useState } from "react";
import { AtSign } from "lucide-react";
import type { ArtistInstagramPostResponse } from "../publicApi";

type PublicInstagramPost = Pick<ArtistInstagramPostResponse, "id" | "mediaUrl" | "thumbnailUrl" | "caption">;

/**
 * The Instagram section of the public artist page. Instagram's image links are signed and expire,
 * so a tile whose image fails to load is hidden instead of shown broken, and when every tile has
 * failed the whole section hides, the same as when the artist has no visible posts (RUN9).
 */
export function PublicInstagramSection({ posts }: { posts: PublicInstagramPost[] }) {
  // Keyed by post AND link, so a refreshed link gets a fresh try.
  const [failedImages, setFailedImages] = useState<ReadonlySet<string>>(() => new Set());
  const srcOf = (post: PublicInstagramPost) => post.mediaUrl ?? post.thumbnailUrl ?? "";
  const keyOf = (post: PublicInstagramPost) => `${post.id}|${srcOf(post)}`;
  const shown = posts.filter((post) => !failedImages.has(keyOf(post)));

  if (shown.length === 0) return null;

  return (
    <section aria-labelledby="instagram-heading" className="space-y-3">
      <h2
        id="instagram-heading"
        className="text-sm font-semibold flex items-center gap-2 text-muted-foreground"
      >
        <AtSign className="h-4 w-4" aria-hidden="true" />
        Instagram
      </h2>
      <div className="grid grid-cols-2 gap-2 page-md:grid-cols-3">
        {shown.map((post) => {
          const key = keyOf(post);
          return (
            <img
              key={post.id}
              src={srcOf(post)}
              alt={post.caption?.slice(0, 80) ?? "Portfolio photo"}
              className="aspect-square w-full object-cover rounded-md"
              loading="lazy"
              onError={() => setFailedImages((prev) => new Set(prev).add(key))}
            />
          );
        })}
      </div>
    </section>
  );
}
