import { describe, it, expect } from "vitest";
import {
  buyerIdLine, draftFrom, draftProblems, draftToRequest, hasCommonPersonalNumberShape, isNipt,
  NIPT_SHAPE_MESSAGE, PERSONAL_NUMBER_MESSAGE, PERSONAL_NUMBER_REQUIRED, type BillingDetailsDraft,
} from "../billingDetails";
import type { BillingDetailsResponse } from "../billing.types";

// RUN17 (D1, D2): the page applies the server's own rules (BillingDetailsRules). Fake ids only.
const EMPTY: BillingDetailsResponse = {
  isComplete: false, billingName: null, addressLine: null, city: null, countryCode: null, idKind: "None",
  nipt: null, personalNumberLast3: null, updatedAt: null,
  prefill: { billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", nipt: "X00000000T" },
};
const DRAFT: BillingDetailsDraft = {
  billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumber: "",
};

describe("billing details rules", () => {
  it("starts the first form from the studio's own name, address and NIPT", () => {
    expect(draftFrom(EMPTY)).toEqual(DRAFT);
    expect(draftFrom({ ...EMPTY, prefill: null }).countryCode).toBe("AL");
  });

  it("starts from what is saved, never with a personal number in the field", () => {
    const saved: BillingDetailsResponse = {
      ...EMPTY, isComplete: true, billingName: "Owner", addressLine: "A", city: "B", countryCode: "XK",
      idKind: "PersonalNumber", personalNumberLast3: "99Z", prefill: null,
    };
    expect(draftFrom(saved)).toMatchObject({ billingName: "Owner", countryCode: "XK", idKind: "PersonalNumber", personalNumber: "" });
  });

  it("accepts a NIPT in any case and with spaces, and refuses another shape", () => {
    expect(isNipt(" x0000 0000t ")).toBe(true);
    expect(isNipt("X0000000T")).toBe(false);
    expect(draftProblems({ ...DRAFT, nipt: "X123" }, false)).toEqual({ nipt: NIPT_SHAPE_MESSAGE });
  });

  it("needs a name, an address, a city and a country", () => {
    expect(Object.keys(draftProblems({ ...DRAFT, billingName: " ", addressLine: "", city: "", countryCode: "" }, false)).sort())
      .toEqual(["addressLine", "billingName", "city", "countryCode"]);
  });

  it("needs a personal number unless one is saved, and refuses symbols", () => {
    const pn: BillingDetailsDraft = { ...DRAFT, idKind: "PersonalNumber", nipt: "" };
    expect(draftProblems(pn, false)).toEqual({ personalNumber: PERSONAL_NUMBER_REQUIRED });
    expect(draftProblems(pn, true)).toEqual({});
    expect(draftProblems({ ...pn, personalNumber: "Z9999-9999Z" }, false)).toEqual({ personalNumber: PERSONAL_NUMBER_MESSAGE });
    expect(draftProblems({ ...pn, personalNumber: "AB12345" }, false)).toEqual({});
  });

  it("treats the usual personal-number shape as a hint only", () => {
    expect(hasCommonPersonalNumberShape("z99999999z")).toBe(true);
    expect(hasCommonPersonalNumberShape("AB12345")).toBe(false);
  });

  it("sends one buyer id, normalised; an empty personal number keeps the saved one", () => {
    expect(draftToRequest({ ...DRAFT, nipt: "x00000000t", countryCode: "al", personalNumber: "Z1" })).toEqual({
      billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumber: null,
    });
    expect(draftToRequest({ ...DRAFT, idKind: "PersonalNumber", personalNumber: " " })).toMatchObject({ nipt: null, personalNumber: null });
    expect(draftToRequest({ ...DRAFT, idKind: "PersonalNumber", personalNumber: "z9999 9999z" })).toMatchObject({ personalNumber: "Z99999999Z" });
  });

  it("shows a saved personal number by its last three characters only", () => {
    expect(buyerIdLine({ ...EMPTY, idKind: "PersonalNumber", personalNumberLast3: "99Z" })).toBe("Personal number ending 99Z");
    expect(buyerIdLine({ ...EMPTY, idKind: "Nipt", nipt: "X00000000T" })).toBe("NIPT X00000000T");
    expect(buyerIdLine(EMPTY)).toBeNull();
  });
});
