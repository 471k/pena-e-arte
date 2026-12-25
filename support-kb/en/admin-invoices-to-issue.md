---
id: admin-invoices-to-issue
type: article
title: "Issue the fiscal invoices (Invoices to issue)"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/invoices"
keywords: ["fiscal invoice", "e-invoice", "tax invoice", "selfcare", "nivf", "nslf", "corrective invoice", "72 hours", "invoices to issue", "nipt", "personal number", "lek", "cash invoice", "bank transfer", "fatura", "vat invoice", "send bill", "tax office", "fiscalization", "accounting", "invoice deadline"]
status: published
---

## Summary

Every card payment, paid refund and paid manual activation needs a fiscal invoice, issued by hand on SelfCare. Cash payments are due at once; card and bank-transfer payments within 72 hours. This list shows each one and what to type, and it records the NIVF once it's issued.

## Steps

1. Open Billing → Invoices to issue in the admin menu. The number next to it is how many items are due or overdue.
2. Each row shows when the payment was received and the deadline (Tirana time: at once for a cash payment, 72 hours later for a card or bank-transfer payment), the studio and the buyer (name, NIPT or personal number, address), what the invoice is for (plan and period; for a refund, the invoice it corrects), the amount in lek, and the status: Due, Overdue, Issued or Not needed.
3. Click "Copy for SelfCare" and paste the buyer, item and amount into SelfCare's invoice form. Then issue the invoice there.
4. Back here, click "Record NIVF", paste the NIVF SelfCare gave the invoice, check the issue date and click "Record NIVF". The row then shows as Issued.
5. Filter by status (to issue, overdue, due, issued, not needed, or all) and by the month the payment was received. The filters are kept in the page's address.

## Tips

- A euro payment is invoiced in lek at the Bank of Albania rate of the payment's day (Tirana). The row shows the lek amount, the euro amount and the rate. If no rate is stored for it, the row says so instead of guessing.
- Cash payments are due at once; card and bank-transfer payments within 72 hours. A cash activation's row says "Cash invoice: issue now, at the moment of payment". Issue the cash invoice on SelfCare when you take the cash, and hand it to the studio. That's why the row shows Overdue until its NIVF is recorded. A manual activation from before the payment method was recorded says "Cash or transfer (not recorded)" and keeps 72 hours.
- A refund needs a corrective invoice linked to the original one: its row names the charge's NIVF once that one is recorded, and "Copy for SelfCare" includes it.
- Typed the NIVF wrong? Click "Edit NIVF" on the issued row. The change goes in the audit log, with the old and the new NIVF.
- The buyer's personal number shows in full only here, on rows still to issue. Elsewhere you see only its last three characters. An issued row keeps the buyer it was invoiced to, even if the studio later changes its details.
- If a row has no business details yet, it says so. The owner adds them on Billing, or you enter them when you activate a cash plan. Card payments can't start without them.
- The TattooOS test studios' items are "Not needed" (tagged "Test studio"). "Needs an invoice" switches one back to due. "Not needed" (with an optional reason) does the opposite for any other item still to issue.
- If nothing is waiting, the page says "Nothing to invoice."

## Warnings

- TattooOS doesn't issue the invoice. SelfCare does, and the deadlines (at the moment of payment for cash, 72 hours for a prepayment) are the law's. Recording an NIVF here only keeps track.
