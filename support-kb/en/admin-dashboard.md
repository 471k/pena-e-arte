---
id: admin-dashboard
type: article
title: "Read the platform dashboard"
topic: "Watching the platform"
audiences: ["admin"]
route: "/platform"
keywords: ["platform overview", "mrr", "kpi"]
status: published
---

## Summary

A snapshot of how the whole platform is doing — how many studios, how much revenue, and which studios need attention.

## Steps

1. View the KPI cards for totals (Total Studios, Active Subscriptions, MRR, ARPA).
2. View the pipeline cards (Trialing, Grace Period, Past Due, Cancelled). They count what the platform actually lets in: a studio with no subscription record is blocked on every request, so it isn't counted as Trialing whatever its trial date says. It still counts in Total Studios.
3. Scroll to the MRR chart.
4. Check "At-Risk Studios" and use "Extend trial" inline (it shows what extending will do before you confirm), or click through to that studio.
5. Check "Refunds": "To pay" lists refunds owed by bank transfer after a POK card plan was cancelled, oldest first with their due date, each with "Mark as paid"; "Paid" shows the last 90 days; "Failed" lists every Stripe refund that failed, newest first, with the studio, amount, when it failed, why, and what to do next.

## Tips

- Whether production itself is healthy (database, Vault, background jobs, failed payments, webhooks, emails) is on its own page: Health in the platform nav. See "Check production health".
- Extending a trial from At-Risk Studios leaves a green receipt above the list that stays until you dismiss it, even after the studio leaves the list: what changed, the time (UTC), and a link to its entry in the audit log.
- Clicking most KPI cards jumps straight to a pre-filtered Studios or Subscriptions list.
- MRR is the monthly subscription revenue from studios on an active paid plan. Yearly plans count as a twelfth of the yearly price. Referral discounts don't reduce it.
- MRR counts plans billed in euros and plans billed in lek. A lek amount is never added to a euro amount as if it were euros. A plan counts at the amount it is actually billed, so a launch-offer subscriber counts at the offer price.
- When some plans are billed in lek, the MRR card's headline is a lek total: lek MRR plus euro MRR converted at the newest Bank of Albania rate the platform has stored, to two decimal places. Under it is the euro total: euro MRR plus lek MRR converted at that same rate. The note under the figures shows both parts (for example "€392 in euros + ALL 4,500 in lek"), the rate and the rate's date. If the rate is more than 7 days old, the note says so. The totals are worked out each time the page loads, so they move a little when the rate moves. The growth figure compares this month and last month at that same rate, so it shows subscriptions changing, not the rate. ARPA follows the same rule: lek first, euro underneath, at the same rate.
- If no Bank of Albania rate is stored, there is no euro total. The MRR card then shows the euro figure with the lek figure under it (for example "+ ALL 4,500") and says that nothing was converted. ARPA then shows one figure per currency.
- The growth figure on the MRR card compares this month with the end of last month at the same rate. It shows plans changing, not the exchange rate moving.
- Past-due studios aren't in MRR — their revenue shows as "at risk" on the Past Due card until they pay or cancel. Studios cancelling at period end still count until their period ends.
- MRR at risk, MRR paused and "cancelling at period end" show each currency as it is (for example "€79 + ALL 5,000"). They are not converted.
- ARPA is MRR divided by paying studios; Free-plan studios aren't counted. With lek plans it counts euro and lek studios together.
- Each chart point is MRR at the end of that month (now, for the current month). Solid points are recorded from the revenue ledger; hollow points and dashed lines are months from before recording began, estimated from current subscriptions (plan changes aren't reflected in those).
- When any month has lek, a "Euro / Lek" switch appears on the MRR trend. The chart shows one currency at a time and converts nothing. Lek has been recorded since 11 December 2026. Lek points before that are hollow, because they are estimates. The MRR card's lek and euro totals are not charted.
- The MRR movements chart below it shows, per month, new, expansion and reactivation revenue stacked upward and contraction and churn stacked downward, with a line for the net change. Only recorded months have movement data — earlier months show as empty. When lek plans have changed, a "Euro / Lek" switch appears there too, and nothing is converted. A studio that moves from one currency to the other shows in grey as "Currency change", not as churn or as a new studio.
- Gross and Net Revenue Retention measure the last full calendar month (the tile names it, e.g. "August 2026"), never the month in progress — a rate over a half-finished month would read near 100% early on and drift down. They compare that month's contraction and churn (gross), plus expansion (net), against the MRR that existed at the start of it. New and reactivated studios aren't counted. They show "—" until a full month of recorded revenue exists. They count euro and lek studios together: lek is converted at the newest Bank of Albania rate, and each tile names the rate's date. If no rate is stored, they show "—" and say so. A studio that moves between euros and lek counts as kept, and only a difference in what it pays counts.
- Suspended studios' revenue is shown as "paused" on the Suspended card, not in MRR.
- "Discounts this month" sums referral discounts and credits actually applied to paid invoices — it doesn't reduce MRR (MRR is contracted revenue). "Discounted this month" and "refunded this month" on the MRR card are euro amounts. Refunds in lek are listed in the Refunds card.
- A past-due studio isn't offered Extend trial: a new trial date wouldn't change anything. A card plan keeps its access while POK tries the payment again (days 1, 3 and 7) and moves to the Free plan if it still fails. A plan paid in cash or by bank transfer is never past due: when its month ends unpaid it stays Active for seven days, shows as "Unpaid" in Subscriptions, and then moves to the Free plan unless you record a payment.
