import { Textarea } from "@/shared/components/ui/textarea";
import {
  Select, SelectContent, SelectItem, SelectTrigger, SelectValue,
} from "@/shared/components/ui/select";
import { Input } from "@/shared/components/ui/input";
import { cn } from "@/shared/utils/cn";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { ReferralSource } from "../appointment.types";
import { FieldLabel } from "./FieldLabel";
import type { TattooIntakeValues } from "./tattooIntakeValidation";

const REFERRAL_SOURCE_OPTIONS: { value: string; label: string }[] = [
  { value: ReferralSource.Instagram,        label: "Instagram" },
  { value: ReferralSource.TikTok,           label: "TikTok" },
  { value: ReferralSource.YouTube,          label: "YouTube" },
  { value: ReferralSource.FriendsAndFamily, label: "Friends & family" },
  { value: ReferralSource.Other,            label: "Somewhere else" },
];

// `in-data-client-page:` (ClientPageLayout): the signed-out form's sizes. A list renders outside the page: `touchItems`.
const HINT = "text-xs text-muted-foreground in-data-client-page:text-base";
const ERROR = "text-xs text-destructive-text in-data-client-page:text-base";
const SHORT_FIELD = "space-y-1.5 in-data-client-page:max-w-105";

interface IntakePartProps {
  value:       TattooIntakeValues;
  onChange:    (value: TattooIntakeValues) => void;
  /** Passed on to the lists: 44px choices (SelectContent). */
  touchItems?: boolean;
}

/** What the client would like done, and in which style. */
export function TattooIdeaFields({ value, onChange, touchItems, descriptionError }: IntakePartProps & { descriptionError?: string }) {
  return (
    <>
      <div className="space-y-1.5">
        <FieldLabel htmlFor="tattooDescription" required>What would you like done?</FieldLabel>
        <p id="tattooDescription-hint" className={HINT}>Style, size, and anything the design should include.</p>
        <Textarea
          id="tattooDescription"
          rows={3}
          aria-describedby="tattooDescription-hint"
          value={value.tattooDescription}
          onChange={(e) => onChange({ ...value, tattooDescription: e.target.value })}
          className={cn("resize-none in-data-client-page:min-h-30 in-data-client-page:resize-y", descriptionError && "border-destructive-text")}
        />
        {descriptionError && <p className={ERROR} role="alert">{descriptionError}</p>}
      </div>

      <div className={SHORT_FIELD}>
        <FieldLabel htmlFor="style">Style (optional)</FieldLabel>
        <Select value={value.style} onValueChange={(v) => onChange({ ...value, style: v })}>
          <SelectTrigger id="style">
            <SelectValue placeholder="Choose a style" />
          </SelectTrigger>
          <SelectContent touchItems={touchItems}>
            {TATTOO_STYLE_OPTIONS.map(({ value: v, label }) => (
              <SelectItem key={v} value={v}>{label}</SelectItem>
            ))}
          </SelectContent>
        </Select>
      </div>
    </>
  );
}

export function ReferralSourceField({ value, onChange, touchItems, otherError }: IntakePartProps & { otherError?: string }) {
  return (
    <div className={SHORT_FIELD}>
      <FieldLabel htmlFor="referralSource">How did you hear about the studio? (optional)</FieldLabel>
      <Select value={value.referralSource} onValueChange={(v) => onChange({ ...value, referralSource: v })}>
        <SelectTrigger id="referralSource">
          <SelectValue placeholder="Choose one" />
        </SelectTrigger>
        <SelectContent touchItems={touchItems}>
          {REFERRAL_SOURCE_OPTIONS.map(({ value: v, label }) => (
            <SelectItem key={v} value={v}>{label}</SelectItem>
          ))}
        </SelectContent>
      </Select>
      {value.referralSource === ReferralSource.Other && (
        <div className="pt-1.5">
          <Input
            id="referralSourceOther"
            aria-label="Tell us where you heard about the studio"
            placeholder="Tell us where…"
            value={value.referralSourceOther}
            onChange={(e) => onChange({ ...value, referralSourceOther: e.target.value })}
            className={cn(otherError && "border-destructive-text")}
          />
          {otherError && <p className={cn(ERROR, "mt-1")} role="alert">{otherError}</p>}
        </div>
      )}
    </div>
  );
}

/** Health details. Never emailed, and never kept in a saved draft (bookingDraft.ts). */
export function SafetyNotesField({ value, onChange }: Omit<IntakePartProps, "touchItems">) {
  return (
    <div className="space-y-1.5">
      <FieldLabel htmlFor="safetyNotes">Anything your artist should know? (optional)</FieldLabel>
      <p id="safetyNotes-hint" className={HINT}>Medical conditions, allergies, medicines or skin concerns.</p>
      <Textarea
        id="safetyNotes"
        rows={2}
        aria-describedby="safetyNotes-hint"
        value={value.safetyNotes}
        onChange={(e) => onChange({ ...value, safetyNotes: e.target.value })}
        className="resize-none in-data-client-page:min-h-24 in-data-client-page:resize-y"
      />
    </div>
  );
}

interface TattooIntakeFieldsProps {
  value:                     TattooIntakeValues;
  onChange:                  (value: TattooIntakeValues) => void;
  tattooDescriptionError?:   string;
  referralSourceOtherError?: string;
}

/** All of them in the signed-in form's order. The signed-out form places the three parts itself (Decision #8). */
export function TattooIntakeFields({ value, onChange, tattooDescriptionError, referralSourceOtherError }: TattooIntakeFieldsProps) {
  return (
    <>
      <TattooIdeaFields value={value} onChange={onChange} descriptionError={tattooDescriptionError} />
      <ReferralSourceField value={value} onChange={onChange} otherError={referralSourceOtherError} />
      <SafetyNotesField value={value} onChange={onChange} />
    </>
  );
}
