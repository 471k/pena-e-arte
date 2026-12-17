import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { FieldHint } from "@/shared/components/ui/field-hint";
import { Select, SelectContent, SelectTrigger, SelectValue } from "@/shared/components/ui/select";
import { CountrySelectItems } from "@/shared/components/ui/country-select-items";
import { cn } from "@/shared/utils/cn";
import {
  hasCommonPersonalNumberShape,
  normalizeId,
  PERSONAL_NUMBER_SHAPE_HINT,
  type BillingDetailsDraft,
  type BillingDetailsField,
} from "../billingDetails";

interface BillingDetailsFieldsProps {
  /** Keeps element ids unique when two forms are on one page. */
  idPrefix:          string;
  draft:             BillingDetailsDraft;
  onChange:          (patch: Partial<BillingDetailsDraft>) => void;
  /** Shown once the user tried to save, so an untouched form doesn't open in red. */
  problems:          Partial<Record<BillingDetailsField, string>>;
  showProblems:      boolean;
  /** The last three characters of a saved personal number; an empty field then keeps it. */
  savedLast3:        string | null;
  disabled?:         boolean;
  /** Smaller text, for the admin's activation form. */
  compact?:          boolean;
}

/**
 * RUN17 (D1): the business details for the tax invoice: name, address, and a NIPT or, only for a studio without one,
 * the owner's personal number. Controlled: the parent owns the draft and decides when to save. Every field has a
 * label, errors are tied to their field (aria-describedby), and the NIPT / personal number choice is a fieldset.
 */
export function BillingDetailsFields({
  idPrefix, draft, onChange, problems, showProblems, savedLast3, disabled = false, compact = false,
}: BillingDetailsFieldsProps) {
  const id = (name: string) => `${idPrefix}-${name}`;
  const problem = (field: BillingDetailsField) => (showProblems ? problems[field] : undefined);
  const labelClass = compact ? "text-xs" : undefined;
  const inputClass = compact ? "h-8 text-xs" : undefined;
  const personalNumber = normalizeId(draft.personalNumber);
  const unusualShape = draft.idKind === "PersonalNumber" && personalNumber.length > 0
    && !problems.personalNumber && !hasCommonPersonalNumberShape(personalNumber);

  function text(field: "billingName" | "addressLine" | "city", label: string, autoComplete: string) {
    const error = problem(field);
    return (
      <div className="space-y-1">
        <Label htmlFor={id(field)} className={labelClass}>{label}</Label>
        <Input
          id={id(field)}
          value={draft[field]}
          onChange={(e) => onChange({ [field]: e.target.value })}
          autoComplete={autoComplete}
          disabled={disabled}
          aria-invalid={!!error}
          aria-describedby={error ? id(`${field}-error`) : undefined}
          className={inputClass}
        />
        {error && <p id={id(`${field}-error`)} className="text-xs text-destructive-text">{error}</p>}
      </div>
    );
  }

  const niptError = problem("nipt");
  const personalNumberError = problem("personalNumber");
  const countryError = problem("countryCode");

  return (
    <div className={cn("space-y-3", compact && "space-y-2")}>
      {text("billingName", "Name on the invoice", "organization")}
      {text("addressLine", "Address", "street-address")}
      <div className="grid gap-3 sm:grid-cols-2">
        {text("city", "City", "address-level2")}
        <div className="space-y-1">
          <Label htmlFor={id("countryCode")} className={labelClass}>Country</Label>
          <Select
            value={draft.countryCode}
            // Radix's hidden native-select shim can send "" once; there is no blank country to choose.
            onValueChange={(v) => { if (v) onChange({ countryCode: v }); }}
            disabled={disabled}
          >
            <SelectTrigger
              id={id("countryCode")}
              aria-invalid={!!countryError}
              aria-describedby={countryError ? id("countryCode-error") : undefined}
              className={inputClass}
            >
              <SelectValue placeholder="Select a country" />
            </SelectTrigger>
            <SelectContent className="max-h-72" showScrollbar>
              <CountrySelectItems />
            </SelectContent>
          </Select>
          {countryError && <p id={id("countryCode-error")} className="text-xs text-destructive-text">{countryError}</p>}
        </div>
      </div>

      <fieldset className="space-y-2" disabled={disabled}>
        <legend className={cn("text-sm font-medium", compact && "text-xs")}>Tax number</legend>
        <div className="flex flex-wrap gap-x-5 gap-y-1 text-sm">
          <label className="flex items-center gap-2">
            <input
              type="radio"
              name={id("idKind")}
              checked={draft.idKind === "Nipt"}
              onChange={() => onChange({ idKind: "Nipt" })}
            />
            My studio has a NIPT
          </label>
          <label className="flex items-center gap-2">
            <input
              type="radio"
              name={id("idKind")}
              checked={draft.idKind === "PersonalNumber"}
              onChange={() => onChange({ idKind: "PersonalNumber" })}
            />
            No NIPT: use my personal number
          </label>
        </div>

        {draft.idKind === "Nipt" ? (
          <div className="space-y-1">
            <Label htmlFor={id("nipt")} className={labelClass}>NIPT</Label>
            <Input
              id={id("nipt")}
              value={draft.nipt}
              onChange={(e) => onChange({ nipt: e.target.value })}
              autoComplete="off"
              spellCheck={false}
              aria-invalid={!!niptError}
              aria-describedby={niptError ? id("nipt-error") : undefined}
              className={cn("uppercase", inputClass)}
            />
            {niptError && <p id={id("nipt-error")} className="text-xs text-destructive-text">{niptError}</p>}
          </div>
        ) : (
          <div className="space-y-1">
            <Label htmlFor={id("personalNumber")} className={labelClass}>Personal number</Label>
            <Input
              id={id("personalNumber")}
              value={draft.personalNumber}
              onChange={(e) => onChange({ personalNumber: e.target.value })}
              placeholder={savedLast3 ? `Saved: ends in ${savedLast3}` : undefined}
              autoComplete="off"
              spellCheck={false}
              aria-invalid={!!personalNumberError}
              aria-describedby={cn(id("personalNumber-hint"), personalNumberError && id("personalNumber-error")) || undefined}
              className={cn("uppercase", inputClass)}
            />
            <FieldHint id={id("personalNumber-hint")}>
              {savedLast3
                ? `Leave it empty to keep the saved number (ending ${savedLast3}). `
                : ""}
              Used only on your tax invoices. It is stored encrypted and never shown in full again.
            </FieldHint>
            {personalNumberError && (
              <p id={id("personalNumber-error")} className="text-xs text-destructive-text">{personalNumberError}</p>
            )}
            {unusualShape && (
              <p role="status" className="text-xs text-warning-text">{PERSONAL_NUMBER_SHAPE_HINT}</p>
            )}
          </div>
        )}
      </fieldset>
    </div>
  );
}
