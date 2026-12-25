---
id: admin-notifications
type: article
title: "Platform alerts"
topic: "Watching the platform"
audiences: ["admin"]
route: "/notifications"
keywords: ["new studio", "registration alert", "notification bell", "email log", "platform alerts", "reminder", "first paying studio", "paying studios", "Resend", "email limit", "invoice reminder", "invoices to issue", "unpaid plan", "cash plan", "new signup", "someone joined", "admin alerts", "bell icon", "studio didn't pay", "emails to admin", "tell me when registered"]
related: ["admin-studios", "admin-studio-detail"]
status: published
---

## Summary

Every time a new studio registers on the platform, you get an email and a bell notification. The bell one shows up live if you're connected; otherwise it's waiting for you next time you open the bell. You're reminded the same way at the first paying studio, at 10 paying studios, and when a day's emails get near Resend's free limit.

## Steps

1. Watch the bell in the header. When a new studio registers while you're logged in, the bell's unread count updates instantly, no refresh needed.
2. Click a "New studio registered" entry in the bell to jump to that studio's detail page.
3. Every admin account also gets the same notice by email, so you won't miss one even while you're signed out.
4. Open Notifications for the full history, including past studio-registration notices, across every studio, not just one.
5. The same bell and email also bring three platform reminders: "First paying studio: switch on the database standby and raise the spend alert to about $90" (once, when the first studio pays), "10 paying studios: upgrade Resend to Pro ($20 a month, no daily limit), as you asked on 10 Dec" (once, with the reminder to build the deposit fee/net and refund history before about 10 studios connect POK), and "Today's emails reached 70 of Resend's 100-a-day free limit" (at most once a day).
6. Invoices to issue: when a card payment, paid refund or paid cash activation needs a fiscal invoice, you get "New invoice to issue: \<studio\>" (one email for all the new ones), and from 08:00 Tirana time a daily line, "Invoices to issue: N overdue, N due within 24 hours", naming the studios. They carry studio names, counts and times only, never the buyer's NIPT, personal number or address. A test studio's items don't remind you.
7. Unpaid plans: when a month paid in cash or by bank transfer ends and no payment is recorded for the next one, you get "Unpaid plan: \<studio\>" (one email for several). It comes from 08:00 Tirana time and at most once a day: when it starts, and again the day before the studio moves to Free. It names the plan, the day the month ended and the day it moves. If the email to the owner couldn't be sent, it says so every day until one goes out. The studio stays on its plan until then. Excluded and test studios aren't in it.

## Tips

- An owner's notification log covers just their own studio. Yours shows this platform-wide event for every studio that has ever registered.
- Paying studios are the studios with a paid POK subscription charge; the TattooOS test studio and the demo studios are never counted. We check the reminders every 5 minutes, and each goes out once even if its email fails (the bell still shows it).
