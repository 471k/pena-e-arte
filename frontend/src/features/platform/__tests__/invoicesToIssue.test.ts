import { describe, it, expect } from "vitest";
import {
  amountLines, buyerIdText, CASH_CAP_LEK, exceedsCashCap, isMonth, isNivf, itemLine, kindLabel, selfCareText, timingLine, tiraneToday,
} from "../invoicesToIssue";
import type { InvoiceToIssue } from "../platform.types";

// RUN17 (D3): what a row shows and what "Copy for SelfCare" puts on the clipboard. Fake ids only.
const ROW: InvoiceToIssue = {
  kind: "Charge", sourceId: "c-1", studioId: "s-1", studioName: "Ink Lab", isTestStudio: false,
  receivedAt: "2026-12-17T09:00:00Z", dueBy: "2026-12-20T09:00:00Z", status: "Due",
  buyer: {
    isComplete: true, fromIssuedRecord: false, name: "Test Owner", address: "Rruga Test 2, Durres, AL",
    idKind: "PersonalNumber", nipt: null, personalNumber: "Z99999999Z", personalNumberLast3: "99Z", personalNumberUnreadable: false,
  },
  planName: "Solo", interval: "Monthly", periodStart: "2026-12-17T09:00:00Z", periodEnd: "2027-01-17T09:00:00Z",
  amount: 20, currency: "EUR", amountLek: 1962.4, rate: 98.12, rateDate: "2026-12-17",
  correctsSourceId: null, correctsNivf: null, nivf: null, issuedOn: null, recordedAt: null, notNeededReason: null,
  paymentMethod: null,
};

describe("invoices to issue: rows and the SelfCare text", () => {
  it("copies the buyer, the item, the lek amount with the euro amount and rate, and when it was received", () => {
    const text = selfCareText(ROW);
    expect(text.split("\n")).toEqual([
      "Buyer: Test Owner",
      "Personal number Z99999999Z",
      "Address: Rruga Test 2, Durres, AL",
      "Item: TattooOS subscription, Solo (monthly), 17 Dec 2026 to 17 Jan 2027",
      expect.stringMatching(/^Amount: ALL 1,962\.40 \(€20 at 98\.12 lek per euro \(Bank of Albania, 17 Dec 2026\)\)$/),
      "Payment received: 17 Dec 2026, 10:00 (Tirana)",
    ]);
  });

  it("a lek item has no euro line, a NIPT buyer shows the NIPT", () => {
    const lek: InvoiceToIssue = {
      ...ROW, currency: "ALL", amount: 2000, amountLek: 2000, rate: null, rateDate: null,
      buyer: { ...ROW.buyer, idKind: "Nipt", nipt: "X00000000T", personalNumber: null, personalNumberLast3: null },
    };
    expect(amountLines(lek).euro).toBeNull();
    expect(buyerIdText(lek)).toBe("NIPT X00000000T");
  });

  it("an issued row shows the last three characters; an unreadable number says so", () => {
    expect(buyerIdText({ ...ROW, buyer: { ...ROW.buyer, personalNumber: null } })).toBe("Personal number ending 99Z");
    expect(buyerIdText({ ...ROW, buyer: { ...ROW.buyer, personalNumber: null, personalNumberUnreadable: true } }))
      .toMatch(/unreadable/);
  });

  it("a refund corrects its charge's invoice; cash says so; no rate says so", () => {
    expect(itemLine({ ...ROW, kind: "Refund", correctsNivf: "0a1b2c3d-1111" })).toMatch(/corrects the invoice with NIVF 0a1b2c3d-1111$/);
    expect(itemLine({ ...ROW, kind: "Refund" })).toMatch(/corrects an invoice not recorded here yet$/);
    expect(itemLine({ ...ROW, kind: "ManualActivation", paymentMethod: "Cash" })).toMatch(/paid in cash$/);
    expect(selfCareText({ ...ROW, kind: "Refund" })).toContain("Refund paid: 17 Dec 2026, 10:00 (Tirana)");
    // The corrective invoice names the invoice it corrects in the text pasted into SelfCare.
    expect(selfCareText({ ...ROW, kind: "Refund", correctsNivf: "0a1b2c3d-1111" }))
      .toContain("Item: Refund on the TattooOS subscription, Solo (monthly), 17 Dec 2026 to 17 Jan 2027: corrects the invoice with NIVF 0a1b2c3d-1111");
    expect(amountLines({ ...ROW, amountLek: null, rate: null, rateDate: null }).lek).toMatch(/no Bank of Albania rate stored/);
  });

  // RUN18 add-on (CASH-INVOICE-TIMING): a manual activation says how it was paid and when its invoice is due.
  it("labels a manual activation by how it was paid: cash now, transfer in 72 hours, unknown as not recorded", () => {
    const cash = { ...ROW, kind: "ManualActivation" as const, paymentMethod: "Cash" as const };
    const transfer = { ...cash, paymentMethod: "BankTransfer" as const };
    const unknown = { ...cash, paymentMethod: null };

    expect(kindLabel(cash)).toBe("Cash activation");
    expect(kindLabel(transfer)).toBe("Bank-transfer activation");
    expect(kindLabel(unknown)).toBe("Manual activation: cash or transfer (not recorded)");
    expect(kindLabel(ROW)).toBe("Card payment");
    expect(kindLabel({ ...ROW, kind: "Refund" })).toBe("Corrective invoice (refund)");

    expect(timingLine(cash)).toBe("Cash invoice: issue now, at the moment of payment");
    expect(timingLine(transfer)).toBe("Paid by bank transfer: issue within 72 hours of receipt");
    expect(timingLine(unknown)).toBe("Cash or transfer (not recorded): issue within 72 hours");
    expect(timingLine(ROW)).toBeNull();

    expect(itemLine(transfer)).toMatch(/paid by bank transfer$/);
    expect(itemLine(unknown)).toMatch(/paid in cash or by bank transfer \(not recorded\)$/);
    expect(selfCareText(cash)).toContain("Item: TattooOS subscription, Solo (monthly), 17 Dec 2026 to 17 Jan 2027, paid in cash");
  });

  it("flags a cash amount above ALL 100,000, and never one it can't work out", () => {
    expect(CASH_CAP_LEK).toBe(100_000);
    expect(exceedsCashCap(100_001)).toBe(true);
    expect(exceedsCashCap(100_000)).toBe(false);
    expect(exceedsCashCap(2_000)).toBe(false);
    expect(exceedsCashCap(null)).toBe(false);
    expect(exceedsCashCap(Number.NaN)).toBe(false);
  });

  it("checks an NIVF's shape and a month, and knows today's date in Tirana", () => {
    expect(isNivf(" 0a1b2c3d-1111-2222-3333-444455556666 ")).toBe(true);
    expect(isNivf("abc")).toBe(false);
    expect(isNivf("0a1b2c3d;--")).toBe(false);
    expect(isMonth("2026-12")).toBe(true);
    expect(isMonth("2026-13")).toBe(false);
    // 23:30 UTC on 17 Dec is 18 Dec in Tirana.
    expect(tiraneToday(new Date("2026-12-17T23:30:00Z"))).toBe("2026-12-18");
  });
});
