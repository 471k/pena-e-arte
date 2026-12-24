---
id: admin-plan-edit
type: article
title: "Create or edit a plan"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/plans/new"
keywords: ["plan price", "usage limits", "feature flags"]
status: published
---

## Summary

Create a new subscription plan or edit an existing one, including its price and usage limits.

## Steps

1. Enter the plan Name and how many months free yearly billing should give (used to suggest a yearly price).
2. Turn on Monthly price and/or Yearly price, entering the price for each.
3. Toggle feature flags: Allow branding removal, API access & webhooks, Marketing campaigns.
4. Set usage limits (Artists, Appointments/mo, SMS per month, Campaign emails per month, Storage) or check "Unlimited". SMS per month can be 0 (no texts; messages go by email). Campaign emails per month always needs a number (0 for none): it has no "Unlimited", and a plan with Marketing campaigns on can't be saved without it.
5. Click Save.

## Tips

- After you save, you're back on the plan list with a green receipt linking the change in the audit log. If saving fails, your changes stay in the form and the message says why.
- A plan must be either fully free (all prices €0) or fully paid — you can't mix a free interval with a paid one.
- Locations isn't enforced yet — multi-location isn't built.
- SMS per month never blocks anything: when a studio uses its allowance, messages go by email instead. Appointments/mo never refuses a client's booking request either; it stops only appointments the studio's staff create, and the owner is asked to upgrade.
- Campaign emails per month does refuse: a campaign larger than what the studio has left this month (UTC) is not sent at all, and the owner sees how many it would send and how many are left. It only applies to a plan that includes marketing campaigns. A plan with no number stored allows none.
- Marketing campaigns lets studios on this plan send campaigns. The switch shows the plan's current setting and is saved with the rest of the form.
- A price that studios are subscribed to can't be changed or deleted until every subscriber on it has been billing-amount-snapshotted (this happens automatically as each one's subscription is created, checked out, or updated). Once snapshotted, the price can be changed — existing subscribers keep their own billed price (grandfathered), and only new sign-ups see the new amount.
