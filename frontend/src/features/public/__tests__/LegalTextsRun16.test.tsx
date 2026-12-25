import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import type { ReactElement } from "react";

import authReducer from "@/features/auth/authSlice";
import { contactApi } from "@/features/public/contactApi";
import { PrivacyPolicyPage, TermsOfServicePage, ClientTermsPage, RefundPolicyPage } from "@/features/public";
import { LEGAL_LAST_UPDATED, LEGAL_VERSION, LEGAL_VERSION_HISTORY } from "@/features/public/legal/legalMeta";
import { FINAL_LEGAL_COPY } from "@/features/public/legal/legalFlags";

// RUN16: counsel's signed answers of 16 Dec 2026 (claude-shared/legal/lawyer-pack-terms-update-2026-12-16-signed.md),
// published word for word. Each line below is copied from the signed pack; the page must contain it exactly.

function renderPage(ui: ReactElement) {
  const store = configureStore({
    reducer: { auth: authReducer, [contactApi.reducerPath]: contactApi.reducer },
    middleware: (getDefault) => getDefault().concat(contactApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter>{ui}</MemoryRouter>
    </Provider>,
  );
  return document.body.textContent!.replace(/\s+/g, " ");
}

const TERMS: ReadonlyArray<[string, string]> = [
  ["2.1", "A new studio gets a 14-day trial with all features and no card (longer if you joined with a referral code; the sign-up page says how long). When the trial ends without a paid plan, your studio moves to the Free plan: nothing is charged, your data stays, and the Free plan’s limits apply. You can choose a paid plan at any time. If a renewal payment fails, our payment partner tries again on days 1, 3 and 7 while you keep your plan; if it still fails, your studio moves to the Free plan. If we suspend a studio’s account (clause 15), we tell you before we delete any data held for it."],
  ["2.2", "Paid plans renew automatically each month or year, by the card you subscribed with through our payment partner (POK), or against our invoice if you pay by bank transfer. If a card renewal fails, clause 5 applies."],
  // The date, and only the date, differs from the signed pack: it said 7 January (LAUNCH-OFFER-END, Legal, 24 Dec 2026).
  ["3.1", "Launch offer. Studios that subscribe by 25 January 2027 pay 80% less than the prices above (Solo 400, Studio 900, Studio Plus 1,800 ALL a month; yearly ten times the monthly offer price). A monthly plan keeps the offer price until we move it to the standard price: we tell you by email at least 30 days before, and the change applies from your first renewal after that. A yearly plan keeps the offer price for the year you paid; its renewal is at the standard price, with the same notice. You can cancel or change plan before the change applies."],
  ["3.5", "the monthly price in force when that year was bought or renewed (for a plan bought at an offer price, the offer’s monthly price)"],
  ["4", "8A. First paid month back"],
  ["4", "Despite clause 9, if TattooOS isn’t right for your studio, cancel in the app during your first paid month (for a yearly plan, within 30 days of the first payment) and we refund that first payment in full. This applies once per studio. Your plan ends on the day you cancel, and the refund is paid as set out in clause 8(f)."],
  ["5.1", "can leave it negative when a refund lands. Our payment partner accepts a card refund only within 55 days of the card payment. After that, the refund can’t go back to the card: you pay the client back directly, for example by bank transfer or in cash, and record it in TattooOS."],
  ["5.2", "Studios that price in euros are offered the same plans in euros: Solo 22, Studio 49 and Studio Plus 99 EUR a month, yearly ten times the monthly price."],
  ["5.4", "(h) If you cancel a yearly plan on our payment partner’s page instead of in TattooOS, your plan stays active until the end of the year you paid for and no refund is due, because you keep the access you paid for. You can still cancel in TattooOS before then to stop at once and receive the refund in (b)."],
  ["5.5", "Moving to a higher monthly plan takes effect at once. We refund the unused part of the month you paid as: amount paid × unused whole days ÷ days in that period, rounded down to the currency’s smallest unit."],
  ["5.5", "We pay refunds by bank transfer to an account in the studio’s own name; we ask you for the bank details by email."],
  ["5.7", "Payments to TattooOS are collected by Ali Kreku (NIPT M12219042B), the business that operates TattooOS. That name appears on the payment page and on your bank statement (“ALI KREKU TIRANA ALB”)."],
];

const REFUND: ReadonlyArray<[string, string]> = [
  ["5.1", "A card deposit can be taken at most 50 days before your appointment, and a booking with a paid card deposit can’t be moved to more than 50 days after the payment."],
  ["5.5", "Moving to a higher monthly plan takes effect at once. We refund the unused part of the month you paid as: amount paid × unused whole days ÷ days in that period, rounded down to the currency’s smallest unit."],
  ["5.5", "We pay refunds by bank transfer to an account in the studio’s own name; we ask you for the bank details by email."],
];

const PRIVACY: ReadonlyArray<[string, string]> = [
  ["5.6", "Health information you enter in the safety field, your client profile or consent forms is never included in our emails or text messages. The general booking notes field is emailed to the studio and your artist, so please don’t put health details there."],
  ["5.6 §2", "notes (sent to the studio and your artist by email)"],
  ["5.7 §1", "Payments to TattooOS are collected by Ali Kreku (NIPT M12219042B), the business that operates TattooOS. That name appears on the payment page and on your bank statement (“ALI KREKU TIRANA ALB”)."],
  ["5.10 §7", "Card payments are made in a form provided by POK, our payment partner. When the form opens, POK and the card-payment providers it uses (for example CyberSource, a Visa company) process your payment details, and POK’s form may also send usage data to Google Analytics. POK’s own privacy notice applies to that form."],
  ["5.11 §11", "Files you upload are stored privately and open only through links that expire after a few minutes."],
  ["5.11 §8", "Backups are kept for up to 30 days (the database for 7). Data you have erased can remain in them until they expire, and is not restored except after a disaster, when erasures are applied again."],
  ["5.12 §8", "Intake forms and tattoo records with their photos: 7 years after your last appointment or account closure, for the same reason as consent forms."],
  ["5.12 §8", "Photos you attach to a booking: 12 months after the appointment, or 30 days after a booking that was cancelled."],
];

describe("RUN16: counsel's signed texts, published word for word", () => {
  afterEach(cleanup);

  it.each(TERMS)("Platform Terms carry pack item %s", (_item, line) => {
    expect(renderPage(<TermsOfServicePage />)).toContain(line);
  });

  it.each(REFUND)("Refund Policy carries pack item %s", (_item, line) => {
    expect(renderPage(<RefundPolicyPage />)).toContain(line);
  });

  it.each(PRIVACY)("Privacy Notice carries pack item %s", (_item, line) => {
    expect(renderPage(<PrivacyPolicyPage />)).toContain(line);
  });

  it("the replaced sentences are gone", () => {
    const terms = renderPage(<TermsOfServicePage />);
    expect(terms).not.toContain("7-day read-only period");
    expect(terms).not.toContain("once that option is available to you");
    expect(terms).not.toContain("the account becomes read-only and may be suspended");
    expect(terms).not.toContain("7 January 2027");
    cleanup();
    const privacy = renderPage(<PrivacyPolicyPage />);
    expect(privacy).not.toContain("The health notes you enter are not included in our emails or text messages.");
    expect(privacy).not.toContain("Database backups are kept for up to 7 days.");
  });

  it("clause 5's heading is the signed one and 8A sits between clauses 8 and 9", () => {
    renderPage(<TermsOfServicePage />);
    const headings = screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);
    expect(headings).toContain("5. Trial and the Free plan");
    expect(headings).not.toContain("5. Trial, grace period and suspension");
    const eight = headings.indexOf("8. Yearly plans: cancelling and refunds");
    expect(headings.slice(eight, eight + 3)).toEqual(["8. Yearly plans: cancelling and refunds", "8A. First paid month back", "9. Monthly plans"]);
  });

  it("counsel 5.9: the payment email's later wording is not used anywhere on the legal pages", () => {
    for (const page of [<TermsOfServicePage key="t" />, <PrivacyPolicyPage key="p" />, <RefundPolicyPage key="r" />, <ClientTermsPage key="c" />]) {
      expect(renderPage(page)).not.toContain("your fiscal invoice from Ali Kreku");
      cleanup();
    }
  });
});

describe("RUN16: the version bump", () => {
  afterEach(cleanup);

  it("LEGAL_LAST_UPDATED and LEGAL_VERSION are the last entry of the history, version 2", () => {
    const last = LEGAL_VERSION_HISTORY[LEGAL_VERSION_HISTORY.length - 1];
    expect(last).toEqual({ version: LEGAL_VERSION, lastUpdated: LEGAL_LAST_UPDATED });
    expect(LEGAL_VERSION).toBe("2");
    expect(LEGAL_VERSION_HISTORY.map((v) => v.version)).toEqual(["1", "2"]);
    expect(LEGAL_VERSION_HISTORY[0].lastUpdated).toBe("25 November 2026");
    // A real date, and later than the version before it.
    const dates = LEGAL_VERSION_HISTORY.map((v) => Date.parse(`${v.lastUpdated} 12:00 UTC`));
    expect(dates.every((d) => Number.isFinite(d))).toBe(true);
    expect(dates[1]).toBeGreaterThan(dates[0]);
    expect(FINAL_LEGAL_COPY).toEqual({ terms: true, clientTerms: true, privacy: true });
  });

  it("every legal page shows the new version line", () => {
    for (const page of [<TermsOfServicePage key="t" />, <PrivacyPolicyPage key="p" />, <RefundPolicyPage key="r" />, <ClientTermsPage key="c" />]) {
      renderPage(page);
      expect(screen.getByText(`Last updated: ${LEGAL_LAST_UPDATED}. Version 2.`)).toBeInTheDocument();
      cleanup();
    }
  });
});
