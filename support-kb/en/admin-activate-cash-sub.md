---
id: admin-activate-cash-sub
type: article
title: "Activate a subscription paid in cash or by bank transfer"
topic: "Studios and subscriptions"
audiences: ["admin"]
keywords: ["cash payment", "record payment", "next month", "renewal", "paid until", "bank transfer", "manual activation", "tax invoice", "cash invoice", "invoice details", "nipt", "personal number", "100,000", "studio paid me", "paid in hand", "wire transfer", "add payment manually", "turn on plan", "gave us money", "enable paid plan"]
status: published
suggested: true
---

## Summary

Record what a studio paid you outside the app, in cash or by bank transfer, instead of by card: the first month of a plan, and every month after it.

## Steps

1. Click "Activate" on the studio (Studios list, Subscriptions list, or the studio's detail page). If a studio already pays in cash or by bank transfer, the button says "Record payment". That's how you record the next month.
2. Pick the plan they paid for. For "Record payment", the plan the studio is on is already picked.
3. Add a note if you like (e.g. the date the payment was received).
4. For a paid plan, pick how the studio paid: cash or bank transfer. For cash, issue the cash invoice on SelfCare at once, at the moment of payment, and hand it to the studio. For a bank transfer, issue the e-invoice within 72 hours of receipt. The activation isn't sent until you pick one.
5. For a paid plan, check "Invoice details". That's the name, address and NIPT (or the owner's personal number, shown by its last three characters) that go on the tax invoice. Use "Change details" to correct them. If the studio has none saved, enter them: the name, the address, and its NIPT or, only if it has none, the owner's personal number. They're saved for the studio, and the activation isn't sent until they're complete. The Free plan needs none.
6. Read "What happens": the plan, its monthly price, the date it's paid through, and when the invoice is due. The first month starts now. The next month of the same plan starts where the last one ended, whether the payment came early or a few days late, so no day is lost or given away. It starts now only when that month would be over already. Another plan starts now too, and the days left on the old one are lost. If the plan includes fewer artists than the studio has, a line says so: they keep working, but the studio can't add another. Nothing is charged; it records a payment already made.
7. Click "Activate subscription", or "Record payment" for the next month. A green receipt then stays on the page until you dismiss it. It shows which studio, its new status and plan, the time (UTC), a link to the audit log entry, and when to issue the invoice, with a link to Invoices to issue.

## Tips

- Only use this for payments made outside the app, in cash or by bank transfer. Card payments go through the studio's own checkout automatically.
- Cash between businesses is limited to ALL 100,000 per payment. If a cash amount, converted to lek, is above that, the form warns you, but it doesn't stop you. Ask for a bank transfer instead.
- If it fails, the form stays open with your plan and note, and tells you why. TattooOS then looks at the studio again: if nothing was recorded, "Try again" is offered; if the payment was recorded after all, the form says through when it's paid and retrying is switched off, so one payment never counts twice.
- If the studio's plan changed while the form was open (another tab, another admin, or a second click), nothing is recorded: "This studio's plan changed while the form was open. Check it, then try again."
- The button is there for every studio that doesn't pay by card: one with no subscription, in its trial, on Free, past due or cancelled gets "Activate", and one that pays in cash or by bank transfer gets "Record payment". A studio that pays by card through POK has neither, because POK would go on charging the card: cancel that plan first, then record the payment.
- Every payment you record for a paid plan has its own item under Invoices to issue, also when the plan and the price stay the same.
- You only see the button once the studio's subscription status has loaded. If it couldn't be loaded on a studio's detail page, the studio shows "Subscription unknown" rather than "No subscription", the subscription actions are hidden, and a Retry button reloads it. On the Studios list, studios and their statuses load together. If they can't be loaded, the list shows an error with "Retry" instead.
