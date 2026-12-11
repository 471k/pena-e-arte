import { chartButtonClass } from "../chartButtonClass";

/** The two currencies plans are billed in. Revenue charts show one at a time (B9, 8 Dec 2026). */
export type RevenueCurrency = "EUR" | "ALL";

const CHOICES: { code: RevenueCurrency; label: string }[] = [
  { code: "EUR", label: "Euro" },
  { code: "ALL", label: "Lek" },
];

interface CurrencySwitchProps {
  /** Names the group for screen readers, e.g. "Currency shown in the MRR trend". */
  label:    string;
  value:    RevenueCurrency;
  onChange: (currency: RevenueCurrency) => void;
}

/** Euro / Lek. The charts render it only when there is lek to show. */
export function CurrencySwitch({ label, value, onChange }: CurrencySwitchProps) {
  return (
    <div role="group" aria-label={label} className="flex items-center gap-1">
      {CHOICES.map(({ code, label: name }) => (
        <button
          key={code}
          type="button"
          onClick={() => onChange(code)}
          aria-pressed={value === code}
          className={chartButtonClass(value === code)}
        >
          {name}
        </button>
      ))}
    </div>
  );
}
