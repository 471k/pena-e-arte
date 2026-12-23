import { ArrowLeft, ArrowRight, Loader2 } from "lucide-react";
import { Link } from "react-router-dom";

interface ChoiceText { title: string; text: string }

/** A way on: a link to another page, or something this page does itself (`onChoose`, with `busy` while it does it). */
export type AccountChoice = ChoiceText & ({ to: string } | { onChoose: () => void; busy: boolean });

const ROW = "group flex min-h-16 w-full items-center justify-between gap-4 py-2 text-left focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

function Words({ title, text }: ChoiceText) {
  return (
    <span className="min-w-0">
      <span className="block font-semibold underline-offset-4 group-hover:underline">{title}</span>
      <span className="block text-sm text-muted-foreground">{text}</span>
    </span>
  );
}

const Arrow = () => <ArrowRight className="size-5 shrink-0 text-link" strokeWidth={1.75} aria-hidden="true" />;

/** Two ways on from an account page, of equal weight: a client account and a studio look the same size here. */
export function AccountChoices({ heading, choices }: { heading?: string; choices: AccountChoice[] }) {
  return (
    <div>
      {heading && <h2 className="mb-2 font-medium text-muted-foreground">{heading}</h2>}
      <ul className="divide-y divide-rule border-y border-rule">
        {choices.map((choice) => (
          <li key={choice.title}>
            {"to" in choice ? (
              <Link to={choice.to} className={ROW}><Words {...choice} /><Arrow /></Link>
            ) : (
              // Not `disabled` while busy: that would take the keyboard's place on the page away.
              <button type="button" aria-disabled={choice.busy} onClick={() => { if (!choice.busy) choice.onChoose(); }} className={ROW}>
                <Words {...choice} />
                {choice.busy ? <Loader2 className="size-5 shrink-0 animate-spin text-link" aria-hidden="true" /> : <Arrow />}
              </button>
            )}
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
