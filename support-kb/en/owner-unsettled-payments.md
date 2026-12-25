---
id: owner-unsettled-payments
type: article
title: "Card payments not settled yet"
topic: "Payments and deposits"
audiences: ["owner"]
route: "/payments"
keywords: ["not settled", "unsettled", "reconciliation", "daily check", "on hold", "held deposit", "waiting for payment", "card provider", "last checked", "check overdue", "disagrees", "stuck payment", "money not arrived", "paid but shows unpaid", "payment stays pending", "pok mismatch", "money is blocked", "payment frozen"]
related: ["owner-payments", "owner-card-money-flow", "owner-connect-pok", "owner-cash-confirm"]
status: published
---

## Summary

"Not settled yet", at the top of Payments, lists the card payments that TattooOS's daily check with POK hasn't settled. It also says when each one was last checked.

## Steps

1. Head to Payments. "Not settled yet" is the box above the search and filters.
2. Each group shows how many payments are in it. Click a group's name to open or close it. "Card provider disagrees" opens by itself, because those need you.
3. Each payment shows the client, the session date, its amount and what that amount is ("on hold, not charged" or "asked, not paid"), and when TattooOS last checked it with POK and what POK said.
4. Click a payment to open it and act: charge or release a hold, refund, or ask the client again.

## Tips

- Card provider disagrees: POK's last answer doesn't match TattooOS's record, for example a payment TattooOS still shows as unpaid that POK says was refunded. The check never guesses in that case. It leaves the payment as it is, for you to look at in TattooOS and in POK Business.
- On hold, not charged yet: the client's card was authorised but not charged. These only exist for card deposits taken before deposits were charged at booking (22 Oct 2026). Charge or release each one from its payment page; card holds don't last forever.
- Waiting for the client to pay: a card payment was started but not paid. Each one says when it will be cancelled automatically (24 hours after it was created); after that the client can start a new one. "Expired" means its time is up and the next check will cancel it.
- "Last checked" tells you when POK last answered about that payment. The check runs every night, and again whenever POK sends an update. "Check overdue" means POK hasn't answered about it for more than a day, so the payment may be out of date; if it stays that way, check "Card deposits — POK" in Studio Settings, under "Payments and artist pay".
- Nothing here is money you've received, so the box never adds the amounts up. You'll find paid money in the list below and in Reports.
- Cash a client said they'd bring isn't repeated here. You'll find it under "Needs you" on your Dashboard ("Cash to confirm").
- Each group shows its 10 oldest payments. To see the rest, use the Pending or On hold filter in the list below.
