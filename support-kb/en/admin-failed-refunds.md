---
id: admin-failed-refunds
type: article
title: "Pay refunds owed, and follow up failed ones"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform"
keywords: ["failed refund", "refund failed", "stripe refund", "refund not received", "refunds to pay", "mark as paid", "bank transfer", "refund owed", "pok refund", "give money back", "send money back", "return money", "reimburse studio", "we owe money", "pay back studio", "studio waiting for money"]
status: published
---

## Summary

Pay the refunds owed by bank transfer after a POK card plan was cancelled, record each one, and follow up older Stripe refunds that didn't go through.

## Steps

1. Open the platform dashboard and scroll to "Refunds". The heading tells you how many are to pay and how old the oldest is.
2. "To pay" lists refunds owed by bank transfer, oldest first: the studio, the amount, when it became owed, and the date it's due (14 days later, per the Terms). A refund past that date says "overdue".
3. Pay it by bank transfer to an account in the studio's own name (support asks the owner for it). Then click "Mark as paid", enter the transfer's reference, and confirm. It moves to "Paid", and it's recorded in the audit log with the amount and currency.
4. "Paid" shows the refunds marked paid in the last 90 days, with the date and the reference.
5. "Failed" lists Stripe refunds that didn't go through. It's history: TattooOS no longer bills through Stripe, so no new one appears. The newest come first. If there are more than 50, it says how many in all.
6. For each one, check the studio, the amount, when it failed, and the reason ("No reason was recorded." when there is none).
7. Follow the next action it gives you: "This refund didn't go through when TattooOS billed through Stripe. Check whether the studio was paid back; if not, pay them by bank transfer. This entry stays as it is afterwards."

## Tips

- Enter the transfer's reference, never an account number. TattooOS stores no bank details, and it refuses anything that looks like an IBAN.
- A refund can be marked paid once. A "no refund" outcome is recorded but never appears under "To pay".
- A failed Stripe refund stays in the "Failed" list afterwards: there's no retry or "resolved" button yet, so paying it back doesn't change it.
- If the list can't be loaded, it says so with "Try again" rather than showing "No failed refunds".
