# GIFT-PACKAGE-HIDE: take gift cards and packages off sale until they can be paid online

- **From:** Claude Desktop (engineering consultation, read-only against the repo)
- **Date:** 2026-12-22, 01:45 Europe/Paris
- **Requester:** Phi, 22 Dec 01:28: "yes" to hiding both until they can be paid online (board H97, decision **C-3**, option (a))
- **Mode:** fully autonomous, no user present. One PR, merged and live-checked.
- **Checked against:** `origin/main` `adb73dbf`. Re-read every quoted line before editing; if it changed, follow the code and say so in the handoff.

## 0. Start

1. `origin/main` contains `adb73dbf`; COLOR-SCHEME-NATIVE is merged and live, or closed. Production and staging healthy.
2. Not Tuesday 04:00–08:00 Paris for a merge or a deploy.
3. Clean worktree from `origin/main`, branch `fix/gift-package-hide-2026-12-22`. First commit: this prompt, copied to `docs/claude/overnight-prompt-gift-package-hide-2026-12-22.md`. Never commit to `main` directly.

## 1. What's wrong today

- `PurchaseGiftCardHandler` and `PurchasePackageHandler` create a POK order and save a pending row. The response carries `clientToken`, but neither page uses it, so there is no card form. Both pages say "check your email to complete payment", and nothing sends that email. **Nobody can pay.**
- "Packages" is in every client's menu (`ClientLayout.tsx`, `/packages/buy`).
- **`POST /api/v1/gift-cards` is anonymous.** For a studio that has connected POK, a stranger can create pending gift cards. One such row **locks the studio's currency for good** (`StudioCurrencyLock.IsLockedAsync` counts any `GiftCard`), and each blocks "Disconnect POK" for 24 hours (`PokDisconnectImpact`, `CardRefundWindow.OrderLifetimeMinutes = 1440`). So hiding the pages isn't enough: the server must refuse.

## 2. Decisions already made

| # | Decision |
|---|---|
| G1 | **One platform switch, off:** `Payments:GiftCardAndPackageSalesEnabled`. Same shape as saved cards (C-9): option → `PaymentProviderCapabilities` → guard in the handlers → capabilities response → UI. |
| G2 | The server refuses both purchases while it is off, before it reads the studio or calls POK. |
| G3 | Hidden from the client menu, the owner menu and quick search. Pages stay reachable by address and explain themselves. No route is removed. |
| G4 | Nothing is deleted: no migration, no row changed. The two reconciliation jobs, the balance lookup, redeem, void, package create/update and "Use a package" on the booking form (it shows only when a client owns one) all keep working. |
| G5 | The "Gift card code" box on the payment step is hidden too: no code can exist, because no card can become `Active`. |
| G6 | The owner's **Catalog** group would hold one item, so it becomes a plain "Services" entry while the switch is off. |

**Flag, don't guess:** building the payment step (C-3 option (b)); whether `StudioCurrencyLock` should ignore `Pending` gift cards; gift-card and package tax or expiry rules.

## 3. Constraints

No new npm or NuGet package. No migration. No `useEffect` for data. TypeScript strict, no `any`. Explicit C# types. Logic in handlers, not endpoints. Tenant scope untouched; no new `IgnoreQueryFilters()`. Every endpoint keeps its policy. No PII in logs. Tests and Help ship in the same PR.

## 4. Do not touch

`PaymentReconciliationJob`, `GiftCardReconciliationJob`, `PackagePurchaseReconciliationJob`, `StudioCurrencyLock.cs`, `PokDisconnectImpact.cs`, `CreateAppointmentCommand.cs`, `RedeemGiftCardCommand.cs`, `VoidGiftCardCommand.cs`; deposit and saved-card flows; `k8s/**` (the switch stays absent there, so it is off everywhere); `docker-compose.yml`.

## 5. Backend

1. `CardDepositOptions.cs`: add `public bool GiftCardAndPackageSalesEnabled { get; init; }`. Comment: off until C-3 (b) builds the payment step; **turning it on without that step brings the fault back**.
2. `appsettings.json`, `Payments`: `"GiftCardAndPackageSalesEnabled": false`.
3. `PaymentProviderCapabilities` (`IPaymentProvider.cs`): last parameter `bool GiftCardAndPackageSalesEnabled = false`, documented like `SavedCardsEnabled`.
4. `PokPaymentProvider.Capabilities`: `GiftCardAndPackageSalesEnabled: cardDeposits.Value.CardDepositsEnabled && cardDeposits.Value.GiftCardAndPackageSalesEnabled`.
5. New `Pena_e_Arte.Application/Payments/GiftCardAndPackageSalesGuard.cs`, modelled on `SavedCardGuard`:

```csharp
public static class GiftCardAndPackageSalesGuard
{
    public const string NotOnSaleMessage =
        "Gift cards and packages can't be bought online yet. Please contact the studio.";

    public static void EnsureOnSale(IPaymentProvider provider)
    {
        if (!provider.Capabilities.GiftCardAndPackageSalesEnabled)
            throw new BusinessRuleViolationException(NotOnSaleMessage);
    }
}
```

6. First statement of `PurchaseGiftCardHandler.Handle` and `PurchasePackageHandler.Handle`: `GiftCardAndPackageSalesGuard.EnsureOnSale(paymentProvider);`. The middleware already answers 422 with the message.
7. `PaymentCapabilitiesResponse`: last parameter `bool GiftCardAndPackageSalesAvailable = false`, set in the "available" return of `GetPaymentCapabilitiesHandler`, documented like `SavedCardsAvailable`.

**Tests**
- Guard: on, off.
- Both handlers, switch off: `BusinessRuleViolationException`; `CreatePaymentHoldAsync` not called; no row saved. For the gift card, also with a slug that doesn't exist: same refusal, so the answer says nothing about the studio.
- `GetPaymentCapabilitiesHandlerTests`: true only when cards are available and the switch is on.
- `PokPaymentProviderTests`: the AND with card deposits.
- `GiftCardHandlerIntegrationTests` and `PackageHandlerIntegrationTests`: the purchase tests build their own `PaymentProviderCapabilities`; add `GiftCardAndPackageSalesEnabled: true` so the later path stays tested.
- One endpoint test: anonymous `POST /api/v1/gift-cards` with a valid body → 422 and the message.

## 6. Frontend

1. `payment.types.ts`: `giftCardAndPackageSalesAvailable?: boolean` (optional, so a new page works with the old API during a deploy). Read it as `=== true` everywhere.
2. `ClientLayout.tsx`: replace `NAV_SECTIONS_WITHOUT_SAVED_CARDS` with one small pure function that drops hrefs from the sections, and drop `/packages/buy` unless on sale, `/clients/me/payment-methods` unless saved cards are on. Top-level entries and group children both. While loading, both are hidden, as Payment Methods is today. Memoise on the two booleans.
3. `OwnerLayout.tsx`: call `useGetPaymentCapabilitiesQuery(undefined, { skip: !tenantId })`; off or loading → the Catalog group becomes the entry `{ label: "Services", href: "/services", icon, tourId: "owner-services-nav" }`; on → the group as today. Quick search reads the same sections, so both pages leave it too.
4. `PurchaseGiftCardPage`: unless on sale, the card shows only: title "Gift cards", text "Gift cards can’t be bought online yet. Contact the studio if you’d like to give one.", and a link "Back to the studio" → `/s/{slug}`. Guests have no capabilities (the endpoint needs a sign-in), so they always see this. Neutral icon, not the red error one.
5. `PurchasePackagePage`: unless on sale: "Packages can’t be bought online yet. Ask your studio about paying for several sessions." and "Back to my studios" → `/my-studios`. Skeleton while capabilities load; don't request the package list.
6. `PackageListPage` and `GiftCardListPage` (owner, by address): unless on sale, a notice above the list: "Clients can’t buy packages online yet, so nothing here is on sale." / "Clients can’t buy gift cards online yet." Hide "New package". The list, the status toggle and Void stay. Empty states then say "No packages yet" / "No gift cards" without "for clients to purchase" and "purchased by clients".
7. `PaymentMethodSelector.tsx`: render `RedeemGiftCardField` only when on sale.

**Tests:** `ClientLayout` (absent by default and while loading, present when on, alongside the saved-cards test); `OwnerLayout` (plain Services, no Packages or Gift Cards; group when on; the tour's `owner-services-nav` target exists in both); both purchase pages (off, on, loading); `PurchaseGiftCardPage.test.tsx` renders as a guest and tests the lek line, so give it a signed-in user with the flag on; both owner lists; `PaymentMethodSelector` (no code box when off); quick search finds neither page. Playwright: `owner-phone-navigation.spec.ts` still reaches "Build your service catalog"; axe on `/s/<slug>/gift-cards/buy` and `/packages/buy`, light and dark.

## 7. Help, part of done

`helpContent.ts`: keep the four articles and their keywords, so a search finds the honest answer.

| Article | Summary | Steps | Tips |
|---|---|---|---|
| `client-gift-cards` | "Gift cards can't be bought online yet." | "To give someone a session, contact the studio: its phone and social links are on its page." | none |
| `client-packages` | "Packages (several sessions paid ahead) can't be bought online yet." | "Ask your studio about paying for several sessions." | "If you already have a package with sessions left, choose it under \"Use a package\" when you book. That booking needs no deposit." |
| `owner-gift-cards` | "Clients can't buy gift cards online yet, so Gift Cards isn't in your menu." | "Nothing to set up for now. This article changes when online sales open." | none |
| `owner-packages` | "Clients can't buy packages online yet, so Packages isn't in your menu." | same | "Packages you created earlier are kept." |

- `owner-…` card-limit tip (line 1503): drop "package, gift card or" → "(or a session payment)".
- Leave the currency-lock, POK-disconnect and data-export sentences: they are still true.
- Manual: `#client-gift-cards`, `#client-packages`, `#owner-gift-cards`, `#owner-packages`: same words, remove their wireframes, captions and buying steps, and correct the access tables; the card-limit callout (line 3138); the owner menu wireframe (line 2569, "Catalog" → "Services").
- Tours: no step mentions either. No change; say so in the PR.
- STUDIO-PAGE runs after this and is told to leave these texts alone.

`docs/claude/architecture.md`: Decisions Log entry; the "AllowAnonymous Exceptions" row for `POST /api/v1/gift-cards` ("refused with 422 while sales are off"); Module Map row 05. `docs/specs/pok-flow-a-go-live-blockers-2026-10-07.md`, C-3: "Decided 22 Dec 2026: (a) hide. (b) stays open", plus what (b) needs: the card form or a payment link that is really sent, a public source for guests (they can't read capabilities), the currency-lock question, tax treatment, and the known gap that a code applied after the card tab loads doesn't change the amount.

## 8. Benchmark

Vagaro sells gift cards and packages from its online store, so hiding them leaves a real gap against the category. It is deliberate and temporary: no sale is better than a sale nobody can complete.

## 9. Live check (read-only; no sign-in, nothing sent)

- `https://tattooos.co/s/ali-kreku/gift-cards/buy` and the same on `app.tattooos.co`: the notice, light and dark, 390 and 1440px.
- `GET /health` healthy; `/version.json` names the merge commit on both hosts.
- Don't call the purchase endpoint on production: the integration test proves the refusal.
- If kubectl works: count `gift_cards` by status and `package_purchases` with `ConfirmedAt` not null. Counts only. **If any gift card is `Active` with a balance, or any package is confirmed, say so at the top of the handoff**; an Active card means the code box must come back.

## 10. Done when

- [ ] One PR merged and live; CI and CodeQL green; no migration; nothing in §4 changed.
- [ ] Both purchase handlers refuse before any read or POK call.
- [ ] Neither page is in a menu or quick search; both pages explain themselves.
- [ ] Help and manual no longer describe buying, redeeming or selling; `architecture.md` and the C-3 row updated.
- [ ] Handoff `claude-shared\handoffs\code-to-desktop-gift-package-hide-2026-12-22.md`, one `log.md` line, Phi's sign-in checks (client menu, owner menu, payment step), words for Marketing.

Commit message: `fix(payments): take gift cards and packages off sale until they can be paid online (C-3a)`
