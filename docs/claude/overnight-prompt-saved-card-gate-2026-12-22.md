# SAVED-CARD-GATE: POK's "Add a card" form loads only after a click

- **From:** Claude Desktop (engineering consultation, read-only against the repo) · **Date:** 2026-12-22, 04:40 Europe/Paris
- **Requester:** Phi, 22 Dec 04:31 (merge everything Code can do into one paste). Source: counsel's signed answer **5.10** (16 Dec 2026), board C9-POK-GATE
- **Mode:** fully autonomous, no user present. One PR, merged and live-checked.
- **Checked against:** `origin/main` `d25ffcd6`. Re-read every quoted line before editing.

## 1. What's wrong

Counsel's condition (5.10): POK's form loads **only after the payer clicks**, with this line above the button: "The card form is provided by POK. Opening it shares technical data with POK and its payment providers." RUN16 (#676) did this for the two deposit checkouts and parked the saved-card form "until C-9 goes on".

**C-9 has been on in production since 31 Oct 2026**: `k8s/overlays/production/api-config-patch.yaml` line 38, `Payments__SavedCardsEnabled: "true"`, with `Payments__CardDepositsEnabled: "true"`. RUN16's report says "behind C-9, off"; `SavedPaymentMethodsPage.tsx`, `PaymentMethodSelector.tsx`, `ClientLayout.tsx`, `SavedCardGuard.cs` and `CardDepositOptions.cs` still say so in comments. So today:

- `SavedPaymentMethodsPage.tsx` mounts `<AddCardForm>` as soon as a client with a studio that takes cards opens "Payment Methods". No click, no line.
- The "Saved card" tab (`PaymentMethodSelector.tsx`, `SavedCardTab`) contacts POK only after "Pay with this card", which is right, but the line is missing.

## 2. Decisions already made

| # | Decision |
|---|---|
| C1 | Same rule as the checkouts: line, button, then the form. The line is `POK_CARD_FORM_NOTICE`, **never reworded**. |
| C2 | `PayByCardButton` gains an optional `label`, default `PAY_BY_CARD_LABEL`. On the saved-cards page it reads "Add a card". Nothing else in it changes. |
| C3 | Once opened, the form stays open: after a card is saved, `formKey` remounts it without a second click. Leaving the page closes it. |
| C4 | Saved-card tab: `POK_CARD_FORM_NOTICE` above "Pay with this card". No extra click: that button is the click. |
| C5 | Correct the comments that say saved cards are off. No behaviour behind them changes. |

## 3. Constraints and "do not touch"

No new package, no migration, no backend behaviour change, no config change (the switch stays on). Don't touch `PokCardForm.tsx`, the deposit checkouts' own gate, `usePOK`, or the 3-D Secure step. No PII in logs. TypeScript strict. Tests and Help in the same PR.

## 4. Build

1. `PayByCardButton.tsx`: `{ onOpen, label = PAY_BY_CARD_LABEL }`.
2. `SavedPaymentMethodsPage.tsx`: `const [formOpened, setFormOpened] = useState(false);` in the available branch: not opened → `<PayByCardButton label="Add a card" onOpen={…} />`; opened → `AddCardForm` as today. The heading "Add a card" and the button must not read as two controls with one name: keep the `h2`, and check the page's outline and tab order. The empty list says "No saved cards yet. Add one below to speed up checkout next time."
3. `SavedCardTab`: the notice above the button, same classes as in `PayByCardButton`.
4. After the click, move focus to the form's container, so keyboard and screen-reader users land on what opened.

**Tests**
- `SavedPaymentMethodsPage.test.tsx`: the test "mounts the AddCardForm widget when card payments are available" becomes: not mounted before the click, the line and the button shown, mounted after it. Add: a second card without a second click; the off state and the no-studio state show no button. The tests that save a card click first.
- `PaymentMethodSelector.test.tsx`: the line stands above "Pay with this card".
- `frontend/e2e/pok-card-form-on-click.spec.ts`: add `/clients/me/payment-methods` with `savedCardsAvailable: true`, using the same host list and the same positive control: **no request to POK's form hosts before the click, at least one after**. Mutation-check it: mount the form at once and the test must fail. If the positive control sees no request after the click, the SDK's add-card form loads differently from the checkout form: find its hosts and add them, don't drop the control.

## 5. Help, part of done

- `client-saved-payment-methods`, step 2: "Click \"Add a card\" to open POK's card form, fill it in and click \"Save card\". Your card details are handled entirely by our payment processor; this app never sees or stores your card number."
- Manual, `#client-saved-payment-methods`: steps, paragraph and wireframe ("Add a card" becomes a button).
- Client tour, "Payment Methods" step: check its text. It points at the menu entry, so no change is expected; say so in the PR.
- `architecture.md`: extend RUN16's 5.10 entry with the saved-card form, and correct any line that says saved cards are off.

**Benchmark:** none used. This is a legal condition of ours, not an industry pattern.

## 6. Live check and done

Read-only, no sign-in: `/version.json` names the merge commit on `tattooos.co`, `app.tattooos.co` and `staging.tattooos.co`; `/health` is healthy. The page needs a sign-in, so it goes in Phi's checks: as a client, open Payment Methods and see the line and the button, with no form until the click. Phi saves no card for this.

- [ ] One PR merged and live; CI and CodeQL green; no config, backend or migration change.
- [ ] No page mounts a POK form without a click: search for `AddCardForm`, `PokCardForm` and `usePOK`, and name each place in the PR.
- [ ] Handoff `claude-shared\handoffs\code-to-desktop-saved-card-gate-2026-12-22.md`; one `log.md` line.

Commit message: `fix(payments): POK's add-card form loads only after a click, with counsel's line (5.10)`
