import { useCallback, useState } from "react";
import { Link } from "react-router-dom";
import { toast } from "sonner";
import { AddCardForm } from "@nebula-ltd/pok-payments-js/react";
import type { AddCardData, PaymentErrorResponse } from "@nebula-ltd/pok-payments-js";
import { CreditCard, Loader2, Star, Trash2 } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { PayByCardButton } from "@/features/payments/components/PayByCardButton";
import { studioTakesNoCards } from "@/features/payments/payment.types";
import { useGetPaymentCapabilitiesQuery } from "@/features/payments/paymentsApi";
import {
  useGetSavedPaymentMethodsQuery,
  useAddSavedPaymentMethodMutation,
  useDeleteSavedPaymentMethodMutation,
} from "../savedPaymentMethodsApi";
import { useAppDispatch } from "@/app/hooks";
import { toastIfEmailNotConfirmed } from "@/features/auth/confirmEmailToast";
import type { SavedPaymentMethodResponse } from "../savedPaymentMethod.types";

function CardRow({ method }: { method: SavedPaymentMethodResponse }) {
  const dispatch = useAppDispatch();
  const [deleteMethod, { isLoading }] = useDeleteSavedPaymentMethodMutation();

  async function handleDelete() {
    const result = await deleteMethod(method.id);
    if ("error" in result) {
      if (!toastIfEmailNotConfirmed(dispatch, result.error)) toast.error("Failed to remove card. Please try again.");
    } else {
      toast.success("Card removed.");
    }
  }

  return (
    <Card>
      <CardContent className="p-4 flex items-center gap-4">
        <div className="flex h-10 w-10 shrink-0 items-center justify-center rounded-full bg-blue-500/10 text-blue-600">
          <CreditCard className="h-4 w-4" />
        </div>
        <div className="min-w-0 flex-1 space-y-1">
          <p className="text-sm font-medium leading-none">
            {method.cardBrand ?? "Card on file"} {method.maskedPan ?? ""}
          </p>
          <p className="text-xs text-muted-foreground">
            {method.expiryMonth && method.expiryYear
              ? `Expires ${method.expiryMonth}/${method.expiryYear}`
              : "Saved card"}
          </p>
        </div>
        {method.isDefault && (
          <span className="flex items-center gap-1 text-xs px-2 py-0.5 rounded-full font-medium bg-amber-500/10 text-amber-800 dark:text-amber-400">
            <Star className="h-3 w-3" />
            Default
          </span>
        )}
        <Button
          variant="outline"
          size="sm"
          onClick={() => void handleDelete()}
          disabled={isLoading}
          className="gap-1.5 text-destructive-text hover:text-destructive-text"
        >
          {isLoading ? <Loader2 className="h-3.5 w-3.5 animate-spin" /> : <Trash2 className="h-3.5 w-3.5" />}
          Remove
        </Button>
      </CardContent>
    </Card>
  );
}

export function SavedPaymentMethodsPage() {
  useDocumentMeta({ title: "Payment Methods — TattooOS", canonical: "/clients/me/payment-methods" });

  // A card is saved against a specific studio's POK merchant (ADR-0001) — a client who
  // hasn't joined any studio yet has nowhere to route a saved card to. Skip both queries
  // in that case and show the same "browse studios" prompt used on the Book/Profile pages,
  // rather than the payment-capabilities check silently reporting cards "unavailable".
  const hasStudio = useAppSelector((s) => s.auth.tenantId) != null;

  const { data: methods, isLoading, isError, refetch } = useGetSavedPaymentMethodsQuery(undefined, { skip: !hasStudio });
  const { data: capabilities, isLoading: isLoadingCapabilities } = useGetPaymentCapabilitiesQuery(undefined, { skip: !hasStudio });
  const dispatch = useAppDispatch();
  const [addMethod, { isLoading: isAdding }] = useAddSavedPaymentMethodMutation();
  const [formKey, setFormKey] = useState(0);
  // Counsel 5.10: POK's form sends data to third parties as soon as it loads, so it loads only after the click. It then
  // stays open: a saved card's fresh form doesn't ask for a second one. Leaving the page closes it.
  const [formOpened, setFormOpened] = useState(false);
  // The button that was clicked is gone once the form opens; the focus goes to what replaced it, once.
  const focusOnMount = useCallback((el: HTMLDivElement | null) => el?.focus(), []);

  const pokEnvironment = capabilities?.pokEnvironment;
  const cardsAvailable = capabilities?.cardPaymentsAvailable === true && !!pokEnvironment;
  // Saving cards has its own platform switch (Payments:SavedCardsEnabled, C-9; on in production since 31 Oct 2026).
  // While it is off, the list and its Remove buttons stay, so a client can always delete a card saved earlier.
  const savingOff = !isLoadingCapabilities && capabilities?.savedCardsAvailable !== true;

  if (!hasStudio) {
    return (
      <div className="min-h-page bg-background">
        <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
          <div className="flex items-center gap-2">
            <CreditCard className="h-5 w-5" />
            <h1 className="font-semibold tracking-tight">Payment Methods</h1>
          </div>
        </header>
        <main className="max-w-2xl mx-auto px-4 py-6">
          <div className="flex flex-col items-center justify-center gap-3 py-16 text-center">
            <CreditCard className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
            <div className="space-y-1">
              <p className="text-sm font-medium">You haven&apos;t joined a studio yet</p>
              <p className="text-xs text-muted-foreground max-w-xs">
                A saved card belongs to a specific studio. Browse studios to get started.
              </p>
            </div>
            <Button asChild size="sm">
              <Link to="/discover">Browse studios</Link>
            </Button>
          </div>
        </main>
      </div>
    );
  }

  async function handleAddCardSuccess(data: AddCardData) {
    const result = await addMethod({
      jwe: data.csFlexCard.jwe,
      securityCode: data.securityCode ?? null,
      firstName: data.billingInfo.firstName,
      lastName: data.billingInfo.lastName,
      email: data.billingInfo.email,
      countryCode: data.billingInfo.countryCode,
      administrativeArea: data.billingInfo.administrativeArea ?? null,
      locality: data.billingInfo.locality ?? null,
      address1: data.billingInfo.address1 ?? null,
      postalCode: data.billingInfo.postalCode ?? null,
      phoneNumber: data.billingInfo.phoneNumber ?? null,
    });

    if ("data" in result && result.data) {
      toast.success(result.data.alreadySaved
        ? "This card is already saved — no second copy was added."
        : "Card saved.");
      // Remounts AddCardForm so it resets to a fresh, empty state for the next card.
      setFormKey((k) => k + 1);
    } else if (!toastIfEmailNotConfirmed(dispatch, result.error)) {
      toast.error("Failed to save card. Please try again.");
    }
  }

  function handleAddCardError(error: PaymentErrorResponse) {
    toast.error(error.message ?? "Failed to save card. Please try again.");
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <CreditCard className="h-5 w-5" />
          <h1 className="font-semibold tracking-tight">Payment Methods</h1>
        </div>
      </header>

      <main className="max-w-2xl mx-auto px-4 py-6 space-y-6">
        <div className="space-y-2">
          {isLoading && (
            <div className="space-y-3" aria-label="Loading saved payment methods">
              {Array.from({ length: 2 }).map((_, i) => (
                <Skeleton key={i} className="h-16 w-full rounded-lg" />
              ))}
            </div>
          )}

          {isError && (
            <div className="flex flex-col items-center justify-center gap-2 py-8 text-center">
              <p className="text-sm text-destructive-text">Failed to load saved payment methods.</p>
              <button
                type="button"
                onClick={() => refetch()}
                className="text-xs underline text-muted-foreground hover:text-foreground"
              >
                Try again
              </button>
            </div>
          )}

          {!isLoading && !isError && methods?.length === 0 && !savingOff && (
            <p className="text-sm text-muted-foreground text-center py-4">
              No saved cards yet. Add one below to speed up checkout next time.
            </p>
          )}

          {!isLoading && !isError && methods?.map((method) => (
            <CardRow key={method.id} method={method} />
          ))}
        </div>

        {savingOff ? (
          <p className="text-sm text-muted-foreground text-center py-4">
            {/* TODO(marketing): the second sentence is a placeholder. */}
            {studioTakesNoCards(capabilities)
              ? "This studio takes deposits in cash, so there's no card to save."
              : "Saving cards isn't available yet. You can pay with a card or in cash when you book."}
          </p>
        ) : (
          <div className="space-y-2">
            <h2 className="text-sm font-semibold">Add a card</h2>

            {isLoadingCapabilities && (
              <div className="flex items-center justify-center py-8 text-muted-foreground gap-2">
                <Loader2 className="h-4 w-4 animate-spin" />
                <span className="text-sm">Preparing form…</span>
              </div>
            )}

            {!isLoadingCapabilities && !cardsAvailable && (
              <p className="text-sm text-destructive-text py-4 text-center">
                Card payments are temporarily unavailable — try again later.
              </p>
            )}

            {!isLoadingCapabilities && cardsAvailable && !formOpened && (
              <PayByCardButton label="Add a card" onOpen={() => setFormOpened(true)} />
            )}

            {!isLoadingCapabilities && cardsAvailable && formOpened && (
              <div ref={focusOnMount} tabIndex={-1} role="group" aria-label="Card form" className="space-y-2 outline-hidden">
                {isAdding ? (
                  <div className="flex items-center justify-center py-8 text-muted-foreground gap-2">
                    <Loader2 className="h-4 w-4 animate-spin" />
                    <span className="text-sm">Saving card…</span>
                  </div>
                ) : (
                  <AddCardForm
                    key={formKey}
                    buttonTitle="Save card"
                    onSuccess={(data) => void handleAddCardSuccess(data)}
                    onError={handleAddCardError}
                    options={{ env: pokEnvironment as "staging" | "production", locale: "en", countrySelect: "modal" }}
                  />
                )}
                <p className="text-xs text-center text-muted-foreground">
                  Your card details are handled entirely by our payment processor — we never see
                  or store your card number.
                </p>
              </div>
            )}
          </div>
        )}
      </main>
    </div>
  );
}
