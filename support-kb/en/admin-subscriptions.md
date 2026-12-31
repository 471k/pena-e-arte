---
id: admin-subscriptions
type: article
title: "Oversee all subscriptions"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/subscriptions"
keywords: ["billing oversight", "subscription status", "dunning", "past due reminders", "exclude from dunning", "unpaid", "cash", "bank transfer", "record payment", "pok", "billed by", "re-sync", "resync", "who hasn't paid", "who owes money", "late payers", "renewal dates", "expiring plans", "paying customers list", "stop nagging emails"]
status: published
suggested: true
---

## Summary

See every studio's subscription status across the platform in one list, so you can review and manage billing situations one by one.

## Steps

1. Filter by status using the chips at the top (Active, Trialing, Grace Period, Past Due, Cancelled, etc.). "Unpaid" shows the plans paid in cash or by bank transfer whose month ended with no payment recorded for the next one. The chip is there only while there are any.
2. Search by studio name or slug.
3. Sort by trial end date, period end date, days overdue, or studio name. The status, the sort and the page are kept in the page's address, so a reload or a shared link opens the same view. The search box isn't, so what you type never goes in an address.
4. Use each row's Extend Trial, Activate, or Cancel Subscription buttons as needed. On a plan paid in cash or by bank transfer, Activate is called Record payment. A studio that pays by card has neither. Each opens the same review as on the Studios list and the studio's page: who it's for, what will happen, and what can't be undone.
5. Each row says who bills the plan: POK (card) or Cash (cash or bank transfer). A card plan shows when it renews, and a cash or transfer plan shows until when it's paid. For a studio with a POK subscription it also shows the subscription's first 8 characters and its state: active, payment failed (POK retrying), cancelled (ends at period end), or checkout not completed.
6. Click "Re-sync with POK" to read that studio's subscription from POK and apply it now, for example when the row looks out of date. The receipt tells you what changed, and the re-sync is recorded in the audit log.
7. Click "cancellations from POK" to open the audit log filtered to that studio's cancellations made from POK's own emails, outside TattooOS.
8. For a Past Due studio, the row shows how many days overdue it is, and it has an "Exclude From Dunning" button. Use it to stop that studio's automated day-1/3/7 reminder emails (e.g. while you're handling their case by hand). Click "Re-enable Reminders" to turn them back on.
9. If a cash or transfer plan's month ended unpaid, it stays Active and says "Unpaid since … · Free on …". The owner gets an email three days before the month ends (not if you recorded a payment in the last seven days), one when it has ended, and another three days later. Then, seven days after the one that it has ended, the studio moves to the Free plan. Click "Record payment" once you have the money, and all of it stops. "Exclude From Dunning" on a plan like that means no emails, and the studio stays on its plan until you turn the reminders on again. Then the owner gets a new email and seven days to pay.
10. At the bottom of the page, the "Data maintenance" card runs two one-time backfills for subscriptions that existed before those features. Step 1 records what each subscription is actually billed, and Step 2 seeds the recorded revenue history behind the dashboard's MRR charts. Run them in that order. Each one asks you to confirm, then shows you what it did. Step 1 also lists every cash-billed studio it assumed a price for, by studio name and slug with the assumed monthly price, each linking to that studio's page so you can review it. Both are safe to run again: only data that's still missing is filled in.
11. "Private file storage" on the same card moves older client files to private storage: Check shows how many there are, Move copies and verifies them and then deletes the public copies. Files that can't be found are only counted.

## Tips

- Every action here leaves a green receipt that stays until you dismiss it. It shows what changed, the time (UTC), and a link to its entry in the audit log. If an action fails, the message gives you the server's reason, and anything you typed is kept.
- A studio paying by card through POK has no "Cancel Subscription" button in this list. Cancel it on the studio's own page or in the Studios list (see "Cancel a studio's subscription"). Cancelled in POK's dashboard instead? The studio moves to the Free plan on its own, and "Re-sync with POK" applies it straight away.
- A studio paying by card through POK keeps working while its payment is past due, because POK retries the card. If every retry fails, it moves to the Free plan.
- TattooOS also checks POK every hour for anything it missed, so the list catches up on its own. It only applies updates for TattooOS plans, including older plans that are no longer offered. Activity from other products on the same POK business account does not change a studio's TattooOS subscription.
- Step 1 lists any cash-billed studios it assumed pay their plan's monthly price — check those are right.
- Step 2 only seeds subscriptions that are active now, so a month before a since-cancelled subscription can read lower than the old estimate.
