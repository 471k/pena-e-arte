---
id: admin-plans
type: article
title: "Manage subscription plans"
topic: "Studios and subscriptions"
audiences: ["admin"]
route: "/platform/plans"
keywords: ["plan catalogue", "pricing", "pok plans", "provision", "card plans", "list of plans", "delete plan", "tiers", "pok missing", "sync plans with pok", "retired plan", "card checkout setup"]
status: published
targets: ["new-plan"]
---

## Summary

This is the catalogue of subscription plans studios can sign up for, plus the POK card plans behind card checkout.

## Steps

1. Browse existing plans as cards (price, features, usage limits, number of subscribed studios).
2. Click "New plan" to create one.
3. Click the pencil icon to edit a plan, or the trash icon to delete it, then confirm.
4. Under "POK plans", check every card plan the catalogue lists for the POK business this environment uses (shown by the first 8 characters of its id). Each one is either Provisioned or Missing.
5. To add the missing ones, click "Provision missing plans". The confirmation first asks POK which of them it already has. Then it tells you how many will be created as live plans on that POK business, and how many already exist on POK and will be linked instead (each linked plan gets a new webhook secret). It lists the linked ones. Click "Yes, create them" (or "Yes, link them" when nothing needs creating).
6. When nothing is missing, the button says "Nothing to provision" and can't be clicked.

## Tips

- Deleting a plan, or saving one on its edit page, leaves a green receipt on this list until you dismiss it, with a link to the entry in the audit log. If it fails, the message gives you the server's reason.
- Free, Solo, Studio and Studio Plus are reset from code on every deploy. Want to change one? Create a new plan instead of editing it. Retired plans (like Pro) show a Retired badge and can't be bought.
- Provisioning first sets the POK business's retry policy for failed charges (retries on days 1, 3 and 7, then unpaid). If POK reads it back differently, it stops before creating any plan and shows you the difference.
- It's safe to run provisioning again. Plans already recorded here are skipped, and a plan POK already has is linked, not created twice. If it stops part-way, the plans already created are kept. Fix the cause it shows and run it again.
- If POK's list of plans can't be read, the confirmation says so and nothing can be confirmed. Provisioning would stop at that point too, so try again later.
- There's no archive button on purpose: archiving a POK plan nobody has subscribed to deletes it.
- The catalogue holds Solo, Studio and Studio Plus, each monthly and yearly in ALL and EUR, as a standard plan and as a launch-offer plan (badged "Launch offer"). Founding plans created earlier stay listed as retired, and no new ones are made. Card checkout uses the plans of the catalogue while billing runs on POK. The panel tells you whether it does, or that paid plans can't be bought in this environment.

## Warnings

- Deleting a plan is permanent and stops new studios from signing up to it — studios already subscribed keep their subscription unaffected.
