import { useEffect } from "react";
import { DEFAULT_OG_IMAGE } from "@/shared/seo/siteRoutes";

export interface DocMeta {
  title:        string;
  description?: string;
  ogImage?:     string;
  canonical:    string;
  /**
   * True asks search engines not to list this page (a studio taken off Discover by its owner, and its
   * artists). The page itself still opens for anyone with the link.
   */
  noindex?:     boolean;
}

const ATTR = "data-doc-meta";

export function useDocumentMeta({ title, description, ogImage, canonical, noindex = false }: DocMeta): void {
  useEffect(() => {
    const prevTitle = document.title;

    // Remove any tags this hook injected on the previous render (handles StrictMode
    // double-fire and hot reloads without leaving duplicate tags in <head>).
    document.querySelectorAll(`[${ATTR}]`).forEach((el) => el.remove());

    function inject(tag: "meta" | "link", attrs: Record<string, string>): void {
      const el = document.createElement(tag);
      Object.entries(attrs).forEach(([k, v]) => el.setAttribute(k, v));
      el.setAttribute(ATTR, "1");
      document.head.appendChild(el);
    }

    document.title = title;
    inject("meta", { property: "og:title",   content: title });
    inject("meta", { property: "og:type",    content: "website" });
    inject("meta", { property: "og:url",     content: canonical });
    inject("meta", { name: "twitter:card",   content: "summary_large_image" });
    inject("meta", { name: "twitter:title",  content: title });

    if (description) {
      inject("meta", { name: "description",             content: description });
      inject("meta", { property: "og:description",      content: description });
      inject("meta", { name: "twitter:description",     content: description });
    }

    // The static index.html tags carry data-doc-meta, so the cleanup above removes them; a page
    // without its own image must therefore fall back to the default one rather than end up with none.
    const image = ogImage ?? DEFAULT_OG_IMAGE;
    inject("meta", { property: "og:image",  content: image });
    inject("meta", { name: "twitter:image", content: image });

    inject("link", { rel: "canonical", href: canonical });

    // No robots tag at all means "index", so one is added only to say the opposite.
    if (noindex) inject("meta", { name: "robots", content: "noindex" });

    return () => {
      document.title = prevTitle;
      document.querySelectorAll(`[${ATTR}]`).forEach((el) => el.remove());
    };
  }, [title, description, ogImage, canonical, noindex]);
}
