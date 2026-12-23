import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { apiErrorBody } from "@/shared/utils/apiError";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { CONTAINER } from "../publicLayout";
import { ClientPageLayout } from "./ClientPageLayout";

// TODO(marketing): these words are new.
const NOT_FOUND = {
  studio: {
    heading: "We can’t find this studio",
    text:    "The link may have a typing mistake, or the studio has closed its page.",
    to:      "/discover?tab=studios",
    action:  "Find a studio",
  },
  artist: {
    heading: "We can’t find this artist",
    text:    "The link may have a typing mistake, or the artist has left TattooOS.",
    to:      "/discover",
    action:  "Find an artist",
  },
} as const;

const NOT_LOADED = {
  heading: "This page didn’t load",
  text:    "Something went wrong on our side, or your connection dropped.",
} as const;

const BUTTON = "min-h-12 px-6 text-base max-page-md:w-full";

interface PublicPageProblemProps {
  what:     keyof typeof NOT_FOUND;
  path:     string;
  /** The rejected query's error. Only the server's 404 says that the page doesn't exist. */
  error:    unknown;
  retrying: boolean;
  onRetry:  () => void;
}

/** A studio's or an artist's page that can't be shown, and why: it isn't there, or it didn't load. */
export function PublicPageProblem({ what, path, error, retrying, onRetry }: PublicPageProblemProps) {
  const missing = apiErrorBody(error)?.status === 404 ? NOT_FOUND[what] : null;
  const { heading, text } = missing ?? NOT_LOADED;
  useDocumentMeta({ title: `${heading} — TattooOS`, canonical: `${SITE_URL}${path}`, noindex: missing !== null });

  return (
    <ClientPageLayout>
      <div role="alert" className={cn(CONTAINER, "pt-12 pb-24 page-md:pt-16")}>
        <h1 className="text-[1.75rem] leading-[1.15] font-semibold tracking-[-0.02em] text-balance page-md:text-[2.5rem]">{heading}</h1>
        <p className="mt-2 max-w-prose text-muted-foreground">{text}</p>
        <div className="mt-6 flex flex-wrap gap-3">
          {missing ? (
            <Button wrapLabel className={BUTTON} asChild><Link to={missing.to}>{missing.action}</Link></Button>
          ) : (
            <>
              {/* loading, not disabled: the button keeps the keyboard while it works. */}
              <Button wrapLabel className={BUTTON} loading={retrying} onClick={onRetry}>
                {retrying ? "Trying again…" : "Try again"}
              </Button>
              <Button wrapLabel variant="outline" className={BUTTON} asChild><Link to="/discover">Go to Discover</Link></Button>
            </>
          )}
        </div>
      </div>
    </ClientPageLayout>
  );
}
