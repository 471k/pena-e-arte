import type { ReactNode } from "react";
import { Link } from "react-router-dom";

const LINK = "whitespace-nowrap text-link underline underline-offset-4 hover:text-foreground";

/** What a client agrees to, under every way of creating an account. `children` says when, up to the comma or "you". */
export function AgreeToTerms({ children }: { children: ReactNode }) {
  return (
    <p className="mt-4 text-sm text-muted-foreground">
      {children} you agree to our <Link to="/client-terms" className={LINK}>Client Terms</Link> and{" "}
      <Link to="/privacy" className={LINK}>Privacy Policy</Link>.
    </p>
  );
}
