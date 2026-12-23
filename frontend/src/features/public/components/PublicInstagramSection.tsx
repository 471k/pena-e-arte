import { useState, type ReactNode } from "react";
import type { ArtistInstagramPostResponse } from "../publicApi";
import { SectionHeading } from "./studio-page/SectionHeading";

type PublicInstagramPost = Pick<ArtistInstagramPostResponse, "id" | "mediaUrl" | "thumbnailUrl" | "caption">;

interface PublicInstagramSectionProps {
  posts:    PublicInstagramPost[];
  /** "Work" where these photos are all there is to see; "Instagram" beside a portfolio. */
  heading?: string;
  /** Said under the heading, so that "Work" doesn't hide where the photos come from. */
  note?:    string;
  /** What stands here instead when there is no photo to show. */
  empty?:   ReactNode;
}

/**
 * The Instagram section of the public artist page. Instagram's image links are signed and expire,
 * so a tile whose image fails to load is hidden instead of shown broken, and so is a post that came without a link. When no
 * tile is left the whole section hides, the same as when the artist has no visible posts (RUN9).
 */
export function PublicInstagramSection({ posts, heading = "Instagram", note, empty = null }: PublicInstagramSectionProps) {
  // Keyed by post AND link, so a refreshed link gets a fresh try.
  const [failedImages, setFailedImages] = useState<ReadonlySet<string>>(() => new Set());
  const srcOf = (post: PublicInstagramPost) => post.mediaUrl || post.thumbnailUrl;
  const keyOf = (post: PublicInstagramPost) => `${post.id}|${srcOf(post)}`;
  const shown = posts.filter((post) => srcOf(post) && !failedImages.has(keyOf(post)));

  if (shown.length === 0) return empty;

  return (
    <section aria-labelledby="instagram-heading">
      <SectionHeading id="instagram-heading">{heading}</SectionHeading>
      {note && <p className="mt-1 text-muted-foreground [overflow-wrap:anywhere]">{note}</p>}
      <div className="mt-4 grid grid-cols-2 gap-2 page-md:grid-cols-3">
        {shown.map((post) => {
          const key = keyOf(post);
          return (
            <img
              key={post.id}
              src={srcOf(post) ?? undefined}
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
