import { Check, Share2 } from "lucide-react";
import { useCopyToClipboard } from "@/shared/hooks/useCopyToClipboard";
import { cn } from "@/shared/utils/cn";

/**
 * Shares a page: the phone's own share sheet where the browser has one, else the address goes to the clipboard and
 * the button says so. Closing the sheet without choosing anything is not an error.
 */
export function ShareButton({ title, url, className }: { title: string; url: string; className?: string }) {
  const [copied, copy] = useCopyToClipboard(2500);

  async function share(): Promise<void> {
    if (typeof navigator.share !== "function") {
      copy(url);
      return;
    }
    try {
      await navigator.share({ title, url });
    } catch (error) {
      if (error instanceof DOMException && error.name === "AbortError") return;
      copy(url); // the sheet couldn't open (a policy, an embedded browser): the address still gets out
    }
  }

  const Icon = copied ? Check : Share2;
  return (
    <>
      <button type="button" onClick={() => void share()} className={cn("inline-flex items-center justify-center", className)}>
        <Icon className="h-[18px] w-[18px] shrink-0" aria-hidden="true" />
        {copied ? "Link copied" : "Share"}
      </button>
      {/* A button's changed words aren't read out by themselves. */}
      <span role="status" className="sr-only">{copied ? "Link copied" : ""}</span>
    </>
  );
}
