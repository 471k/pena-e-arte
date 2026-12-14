import { useEffect, useRef, type AnchorHTMLAttributes } from "react";
import { toast } from "sonner";
import { signedLinkLifetimeMs } from "@/shared/uploads/signedLinks";

interface StoredFileLinkProps extends Omit<AnchorHTMLAttributes<HTMLAnchorElement>, "href" | "target" | "rel"> {
  href: string;
  /** Asks the server for the record again, which brings a new link. Without it the person is told to reload. */
  onExpired?: () => void;
}

/**
 * Opens a stored file in a new tab. Private files come with a link that works for a few minutes; on a page left open
 * for longer, storage would answer with a raw error page, so an expired link is caught here instead.
 */
export function StoredFileLink({ href, onExpired, onClick, children, ...props }: StoredFileLinkProps) {
  // Measured from when the page first showed this link, not read against the clock in the link: a device whose clock
  // is wrong would otherwise see every link as expired.
  const shownAt = useRef(0);
  useEffect(() => {
    shownAt.current = Date.now();
  }, [href]);

  return (
    <a
      {...props}
      href={href}
      target="_blank"
      rel="noopener noreferrer"
      onClick={(e) => {
        const lifetime = signedLinkLifetimeMs(href);
        if (lifetime !== null && Date.now() - shownAt.current > lifetime) {
          e.preventDefault();
          if (onExpired) {
            onExpired();
            toast.info("This link had expired. We're getting a new one: open it again in a moment.");
          } else {
            toast.info("This link has expired. Reload the page, then open it again.");
          }
          return;
        }
        onClick?.(e);
      }}
    >
      {children}
    </a>
  );
}
