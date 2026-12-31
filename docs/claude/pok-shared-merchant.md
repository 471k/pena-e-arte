# The shared POK merchant: TattooOS and Vetaura

TattooOS bills its studios through POK Subscriptions. Vetaura, another product of the same owner, will bill through
the same POK business. One merchant account, two independent applications. This file holds the boundary between them,
what was checked, and what is still open. The rule that sends you here is in `CLAUDE.md` and `AGENTS.md`.

It covers TattooOS's own billing (Flow B) only. A client paying a studio (Flow A) uses the studio's own POK account and
has nothing to do with Vetaura.

This repository is public. No key, no full POK id, no customer and no local path goes in here. Where Vetaura's documents
are kept is written down in the private `claude-shared/handoffs/pok-cross-product-sync.md`.

## What is shared, and who may touch it

| Shared on POK | TattooOS's side | What the other product must do |
|---|---|---|
| Event list (`GET subscription-events`) | The hourly catch-up stores only events of plans in `pok_subscription_plans` under that merchant, archived ones included, compared exactly. The rest is counted once per run ("of plans that aren't ours") and never stored | Do the same with its own plans |
| Plans | Created and reused by exact name, amount, currency, frequency, charge limit and webhook address (`FindReusable`). Every name starts with "TattooOS". The app never archives a plan | Its own prefix. Never edit, archive or rotate a plan it didn't create |
| Retry policy | **Provision** writes "days 1, 3, 7, then unpaid" and reads it back, every time it runs, under the name "TattooOS default" | Read it, never write it. Compare the days and the final state, not the name |
| Webhooks | Each plan has its own address and secret. An event of an unknown plan is refused with 400 | Its own address on each of its plans |
| Customer reference | TattooOS sends the studio's id, a bare GUID, and reads a bare GUID as a studio | Never a bare GUID: put a product prefix in front |
| API key | Its own key, in its own Vault | Its own key. Revoking one must not stop the other |
| Balance | One for both. TattooOS's revenue comes from its own charge rows, never from POK's balance | The same |

**A limit both share:** the catch-up reads at most 2,000 events (20 pages of 100) of the last 72 hours per merchant, and
the other product's events count towards it. Past that it logs a warning, and what lies beyond isn't read in that run.

## Which TattooOS system reads which merchant (checked 30 December 2026)

| System | Billing | Merchant whose events it reads |
|---|---|---|
| Production | POK | production |
| Deployed staging | `None` | none: the job does nothing |
| Local development | only when somebody starts it with the staging key | staging, for as long as it runs |

So a subscription that Vetaura creates on POK's **staging** business reaches no running TattooOS. One on the
**production** business does: the filter must be live in production before Vetaura's first subscription there.

## State

| Date | What | Result |
|---|---|---|
| 26 Dec 2026 | #791 opened: ownership filter in the catch-up, guard before processing for rows stored earlier, tests, Help | CI green on `52e016ae` |
| 30 Dec 2026 | #791 reviewed against main (`2e96a2f5`) and brought up to date | No overlap with later work, no conflict. Plan rows are only ever added, so an archived, founding or launch-offer plan stays ours and its renewals keep working. Added: the skipped events as one number in the run's summary line, a test over two pages, this file and the rule |
| 30 Dec 2026 | Run against POK's **staging** business with the real client and the 44 real events of early December (8 plans), reads only, in a throwaway database. One of our plans was left out of the catalogue, so its events stood for the other product | 10 of its 10 events only counted, none stored. 34 of our 34 stored, 13 of them of two archived plans. A second run stored nothing. A row of the left-out plan, stored as before the fix, was marked done with no call to POK, no notification and no change to the studio. One of our charges was processed and recorded once. Plans and retry policy the same before and after |
| 30 Dec 2026 | #791 live in production (`7f92db27`), looked at after five hourly runs | Every run: 0 events fetched, 0 "of plans that aren't ours", nothing stored, no error, no warning. POK had no new subscription event there in that time, so the filter had nothing to leave out yet. That it does so is shown by the row above and by the tests |

**Open**

- The other product's first subscription on **staging**: repeat the staging run with our full catalogue. Its events must be
  exactly the ones counted as not ours.
- Its first subscription in **production**: the summary line must count its events under "of plans that aren't ours", and
  nothing of them may be stored.

Add a row to the table whenever something here changes: what, the commit, how it was checked, what it means for the
other product.
