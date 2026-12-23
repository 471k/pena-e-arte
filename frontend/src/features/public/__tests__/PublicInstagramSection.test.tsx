import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup, fireEvent } from "@testing-library/react";
import { PublicInstagramSection } from "@/features/public/components/PublicInstagramSection";
import type { ArtistInstagramPostResponse } from "@/features/public/publicApi";

// RUN9 IG-URL: Instagram's signed image links expire after about 4 days. Until the nightly sync
// refreshes them, a broken tile is hidden, and the section hides when every tile has failed.

const POSTS: ArtistInstagramPostResponse[] = [
  { id: "p1", instagramMediaId: "m1", mediaUrl: "https://cdn/1.jpg", thumbnailUrl: null, caption: "one", mediaType: "IMAGE", postedAt: "2026-12-01T09:00:00Z", isVisible: true },
  { id: "p2", instagramMediaId: "m2", mediaUrl: "https://cdn/2.jpg", thumbnailUrl: null, caption: "two", mediaType: "IMAGE", postedAt: "2026-12-02T09:00:00Z", isVisible: true },
];

afterEach(() => cleanup());

describe("PublicInstagramSection", () => {
  it("shows the heading and one image per post", () => {
    render(<PublicInstagramSection posts={POSTS} />);

    expect(screen.getByRole("heading", { name: "Instagram" })).toBeInTheDocument();
    expect(screen.getAllByRole("img")).toHaveLength(2);
  });

  it("hides a tile whose image fails to load", () => {
    render(<PublicInstagramSection posts={POSTS} />);

    fireEvent.error(screen.getByRole("img", { name: "one" }));

    expect(screen.queryByRole("img", { name: "one" })).not.toBeInTheDocument();
    expect(screen.getByRole("img", { name: "two" })).toBeInTheDocument();
  });

  // React leaves an empty address out, so no load fails and nothing would hide the tile.
  it("leaves out a post that came without a picture", () => {
    render(<PublicInstagramSection posts={[POSTS[0], { ...POSTS[1], mediaUrl: null }]} />);

    expect(screen.getAllByRole("img")).toHaveLength(1);
    expect(screen.queryByRole("img", { name: "two" })).not.toBeInTheDocument();
  });

  it("hides the whole section when every tile fails", () => {
    const { container } = render(<PublicInstagramSection posts={POSTS} />);

    fireEvent.error(screen.getByRole("img", { name: "one" }));
    fireEvent.error(screen.getByRole("img", { name: "two" }));

    expect(screen.queryByRole("heading", { name: "Instagram" })).not.toBeInTheDocument();
    expect(container).toBeEmptyDOMElement();
  });

  it("can say where the photos come from, under another heading", () => {
    render(<PublicInstagramSection posts={POSTS} heading="Work" note="From Maria’s Instagram" />);

    expect(screen.getByRole("region", { name: "Work" })).toHaveTextContent("WorkFrom Maria’s Instagram");
  });

  it("shows what the page gives it instead, with no posts and once every tile has failed", () => {
    const { rerender } = render(<PublicInstagramSection posts={[]} empty={<p>Nothing yet</p>} />);
    expect(screen.getByText("Nothing yet")).toBeInTheDocument();

    rerender(<PublicInstagramSection posts={[POSTS[0]]} empty={<p>Nothing yet</p>} />);
    expect(screen.queryByText("Nothing yet")).not.toBeInTheDocument();
    fireEvent.error(screen.getByRole("img", { name: "one" }));
    expect(screen.getByText("Nothing yet")).toBeInTheDocument();
  });

  it("renders nothing with no posts", () => {
    const { container } = render(<PublicInstagramSection posts={[]} />);

    expect(container).toBeEmptyDOMElement();
  });
});
