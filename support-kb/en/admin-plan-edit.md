---
id: admin-plan-edit
type: article
title: "Create or edit a plan"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/plans/new"
keywords: ["plan price", "usage limits", "feature flags", "change price", "raise the price", "add new tier", "max artists", "sms limit", "yearly discount", "set plan features"]
status: published
---

## Summary

Create a new subscription plan or edit an existing one, including its price and usage limits.

## Steps

1. Enter the plan Name and how many months free yearly billing should give (used to suggest a yearly price).
2. Turn on Monthly price and/or Yearly price, entering the price for each.
3. Switch the feature flags on or off: Allow branding removal, API access & webhooks, Marketing campaigns.
4. Set the usage limits (Artists, Appointments/mo, SMS per month, Campaign emails per month, Storage) or tick "Unlimited". SMS per month can be 0 (no texts; messages go by email). Campaign emails per month always needs a number (0 for none). It has no "Unlimited", and a plan with Marketing campaigns on can't be saved without it.
5. Click Save.

## Tips

- After you save, you're back on the plan list, with a green receipt that links to the change in the audit log. If saving fails, your changes stay in the form and the message tells you why.
- A plan must be either fully free (all prices €0) or fully paid — you can't mix a free interval with a paid one.
- Locations isn't enforced yet: multi-location isn't built.
- SMS per month never blocks anything. When a studio uses up its allowance, messages go by email instead. Appointments/mo never refuses a client's booking request either. It stops only the appointments the studio's staff create, and the owner is asked to upgrade.
- Campaign emails per month does refuse. If a campaign is larger than what the studio has left this month (UTC), it isn't sent at all, and the owner sees how many it would send and how many are left. It only applies to plans that include marketing campaigns. A plan with no number stored allows none.
- Marketing campaigns lets studios on this plan send campaigns. The switch shows the plan's current setting, and it's saved with the rest of the form.
- A price that studios are subscribed to can't be changed or deleted until every subscriber on it has been billing-amount-snapshotted (this happens automatically as each one's subscription is created, checked out, or updated). Once snapshotted, the price can be changed — existing subscribers keep their own billed price (grandfathered), and only new sign-ups see the new amount.
