import type { BillingDetailsResponse, BillingIdKind, UpdateBillingDetailsRequest } from "./billing.types";

/**
 * RUN17 (D1, D2): the business details for the tax invoice, as a form draft. The same rules as the server
 * (BillingDetailsRules): name, address, city and country required; a NIPT is a letter, 8 digits and a letter; a
 * personal number is letters and digits only (5 to 20), and its common Albanian shape is only a hint, never a block.
 */
export interface BillingDetailsDraft {
  billingName:    string;
  addressLine:    string;
  city:           string;
  countryCode:    string;
  idKind:         BillingIdKind;
  nipt:           string;
  /** Typed by the user only: the page never has a saved number (it shows the last three characters). */
  personalNumber: string;
}

export type BillingDetailsField = "billingName" | "addressLine" | "city" | "countryCode" | "nipt" | "personalNumber";

export const NIPT_SHAPE_MESSAGE = "The NIPT is a letter, 8 digits and a letter.";
export const PERSONAL_NUMBER_MESSAGE = "Use letters and digits only (5 to 20).";
export const PERSONAL_NUMBER_REQUIRED = "Enter the personal number.";
export const PERSONAL_NUMBER_SHAPE_HINT =
  "This doesn't look like the usual personal number (a letter, 8 digits and a letter). Check it before you save; you can still save it.";

/** Upper-case, no spaces: how the server compares and stores a NIPT or a personal number. */
export function normalizeId(value: string): string {
  return value.replace(/\s+/g, "").toUpperCase();
}

const NIPT = /^[A-Z]\d{8}[A-Z]$/;
const PLAUSIBLE_PERSONAL_NUMBER = /^[A-Z0-9]{5,20}$/;

export function isNipt(value: string): boolean {
  return NIPT.test(normalizeId(value));
}

/** The common shape only: a hint on the page (RUN17 §3), not a rule. */
export function hasCommonPersonalNumberShape(value: string): boolean {
  return NIPT.test(normalizeId(value));
}

/** The form's starting values: what is saved, or, the first time, the studio's own name, address and NIPT. */
export function draftFrom(details: BillingDetailsResponse): BillingDetailsDraft {
  const prefill = details.prefill;
  const idKind: BillingIdKind = details.idKind === "PersonalNumber" ? "PersonalNumber" : "Nipt";
  return {
    billingName:    details.billingName ?? prefill?.billingName ?? "",
    addressLine:    details.addressLine ?? prefill?.addressLine ?? "",
    city:           details.city ?? prefill?.city ?? "",
    countryCode:    details.countryCode ?? prefill?.countryCode ?? "AL",
    idKind,
    nipt:           details.nipt ?? prefill?.nipt ?? "",
    personalNumber: "",
  };
}

/**
 * What stops a save, per field. `hasSavedPersonalNumber`: an empty personal number then keeps the saved one.
 * The messages never repeat the value.
 */
export function draftProblems(
  draft: BillingDetailsDraft,
  hasSavedPersonalNumber: boolean,
): Partial<Record<BillingDetailsField, string>> {
  const problems: Partial<Record<BillingDetailsField, string>> = {};
  if (!draft.billingName.trim()) problems.billingName = "Enter the name for the invoice.";
  if (!draft.addressLine.trim()) problems.addressLine = "Enter the address.";
  if (!draft.city.trim()) problems.city = "Enter the city.";
  if (!/^[A-Za-z]{2}$/.test(draft.countryCode.trim())) problems.countryCode = "Choose the country.";
  if (draft.idKind === "Nipt") {
    if (!isNipt(draft.nipt)) problems.nipt = NIPT_SHAPE_MESSAGE;
  } else {
    const personalNumber = normalizeId(draft.personalNumber);
    if (personalNumber.length === 0) {
      if (!hasSavedPersonalNumber) problems.personalNumber = PERSONAL_NUMBER_REQUIRED;
    } else if (!PLAUSIBLE_PERSONAL_NUMBER.test(personalNumber)) {
      problems.personalNumber = PERSONAL_NUMBER_MESSAGE;
    }
  }
  return problems;
}

export function draftToRequest(draft: BillingDetailsDraft): UpdateBillingDetailsRequest {
  return {
    billingName:    draft.billingName.trim(),
    addressLine:    draft.addressLine.trim(),
    city:           draft.city.trim(),
    countryCode:    draft.countryCode.trim().toUpperCase(),
    idKind:         draft.idKind,
    nipt:           draft.idKind === "Nipt" ? normalizeId(draft.nipt) : null,
    personalNumber: draft.idKind === "PersonalNumber" ? normalizeId(draft.personalNumber) || null : null,
  };
}

/** One line for a saved buyer id, as the owner and the admin see it. */
export function buyerIdLine(details: BillingDetailsResponse): string | null {
  if (details.idKind === "Nipt" && details.nipt) return `NIPT ${details.nipt}`;
  if (details.idKind === "PersonalNumber" && details.personalNumberLast3) {
    return `Personal number ending ${details.personalNumberLast3}`;
  }
  return null;
}
