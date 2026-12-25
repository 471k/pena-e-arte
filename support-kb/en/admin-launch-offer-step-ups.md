---
id: admin-launch-offer-step-ups
type: article
title: "See the launch offer step-ups"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/launch-offer-step-ups"
keywords: ["launch offer", "step-up", "standard price", "offer ended", "price change notice", "discount ending", "price goes up", "promo price ends", "intro price over", "moving to higher price", "early bird ending"]
status: published
---

## Summary

A read-only list of studios on a launch offer price that move to the standard price after the offer ends.

## Steps

1. Open Billing → Offer step-ups in the admin menu.
2. Each row shows the studio, its plan and standard price, when the notice was sent, the earliest move and the state.
3. Filter by state: notice not sent yet, notice sent, move scheduled, moved, not paid (on Free), or not moved. The filter and the page are kept in the page's address.
4. Click a studio's name to open its page.

## Tips

- No move happens before the first renewal at least 30 days after the notice. Dates are in Europe/Tirane, the offer's time zone.
- There are no actions on this page. The hourly job sends the notices and schedules the moves. It stays off until the step-up is switched on.
- If the saved card isn't charged at the move, the studio keeps its plan while the card is tried again on days 1, 3 and 7. After that it moves to the Free plan and the row says "Not paid, on Free".
