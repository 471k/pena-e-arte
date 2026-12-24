import { Link, useLocation, useNavigate } from "react-router-dom";
import { ChevronLeft } from "lucide-react";

const CLASS: string =
  "-ml-1 inline-flex min-h-11 max-w-full items-center gap-2 rounded-sm px-1 text-left text-muted-foreground transition-colors " +
  "hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

/** Back to where the visitor came from inside the app; for a visitor who opened the link directly, or with `always`, `to`. */
export function ClientPageBackLink({ to, label, always = false }: { to: string; label: string; always?: boolean }) {
  const navigate = useNavigate();
  const location = useLocation();
  // React Router gives the very first history entry key "default". Anything navigated to from within the app gets a
  // real key, and only then is there somewhere to go back to without leaving the site.
  const canGoBack = !always && location.key !== "default";
  const icon = <ChevronLeft className="h-[18px] w-[18px] shrink-0" aria-hidden="true" />;

  return canGoBack
    ? <button type="button" onClick={() => navigate(-1)} className={CLASS}>{icon}Back</button>
    : <Link to={to} className={CLASS}>{icon}<span className="min-w-0 [overflow-wrap:anywhere]">{label}</span></Link>;
}
