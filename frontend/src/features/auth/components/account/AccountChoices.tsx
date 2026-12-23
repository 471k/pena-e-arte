import { ArrowLeft, ArrowRight } from "lucide-react";
import { Link } from "react-router-dom";

export interface AccountChoice { to: string; title: string; text: string }

/** Two ways on from an account page, of equal weight: a client account and a studio look the same size here. */
export function AccountChoices({ heading, choices }: { heading?: string; choices: AccountChoice[] }) {
  return (
    <div>
      {heading && <h2 className="mb-2 font-medium text-muted-foreground">{heading}</h2>}
      <ul className="divide-y divide-rule border-y border-rule">
        {choices.map(({ to, title, text }) => (
          <li key={to}>
            <Link
              to={to}
              className="group flex min-h-16 items-center justify-between gap-4 py-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
            >
              <span className="min-w-0">
                <span className="block font-semibold underline-offset-4 group-hover:underline">{title}</span>
                <span className="block text-sm text-muted-foreground">{text}</span>
              </span>
              <ArrowRight className="size-5 shrink-0 text-link" strokeWidth={1.75} aria-hidden="true" />
            </Link>
          </li>
        ))}
      </ul>
    </div>
  );
}

export function BackToSignIn() {
  return (
    <Link
      to="/login"
      className="mt-4 inline-flex min-h-11 items-center gap-2 rounded-sm text-link underline underline-offset-4 hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
    >
      <ArrowLeft className="size-[18px]" strokeWidth={1.75} aria-hidden="true" />
      Back to sign in
    </Link>
  );
}
