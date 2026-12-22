import { useState } from "react";
import { Link, useParams } from "react-router-dom";
import { toast } from "sonner";
import { Gift, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { currencyLabel, lekReferenceApplies } from "@/shared/utils/formatCurrency";
import { Money } from "@/shared/components/Money";
import { MoneyInput, hasAtMostCurrencyMinorUnits, tooManyDecimalsMessage } from "@/shared/components/ui/money-input";
import { useAppSelector } from "@/app/hooks";
import { useGetPaymentCapabilitiesQuery } from "@/features/payments/paymentsApi";
import { useGiftCardAndPackageSales } from "@/features/payments/useGiftCardAndPackageSales";
import { useGetPublicStudioQuery } from "@/features/public/publicApi";
import { usePurchaseGiftCardMutation } from "../giftCardsApi";

const PRESET_AMOUNTS = [25, 50, 100, 200];

/** `/s/{slug}/gift-cards/buy`. Gift cards aren't sold online until their payment step exists (C-3:
 * Payments:GiftCardAndPackageSalesEnabled, off everywhere), so today everyone sees the notice. Guests can't read
 * capabilities (the endpoint needs a sign-in), so they see it even once a signed-in client can buy: selling to guests
 * needs a public source for the switch first (C-3 option (b)). */
export function PurchaseGiftCardPage() {
  const { slug } = useParams<{ slug: string }>();
  // Skipped for a guest rather than letting a 401 trip baseQuery's session-expired handling for a visitor who was
  // never signed in.
  const isAuthenticated = !!useAppSelector((s) => s.auth.token);
  const { onSale, isLoading } = useGiftCardAndPackageSales({ skip: !isAuthenticated });
  useDocumentMeta({ title: onSale ? "Buy a Gift Card — TattooOS" : "Gift cards — TattooOS", canonical: "/gift-cards/buy" });

  return (
    <main className="min-h-screen bg-background flex items-center justify-center p-4">
      <Card className="w-full max-w-md">
        <CardHeader>
          <CardTitle as="h1" className="flex items-center gap-2 text-base">
            <Gift className="h-5 w-5" aria-hidden="true" />{onSale ? "Buy a gift card" : "Gift cards"}
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-4">
          {isLoading ? (
            <div className="space-y-3" aria-label="Loading gift cards" role="status">
              <Skeleton className="h-4 w-full" />
              <Skeleton className="h-4 w-2/3" />
            </div>
          ) : onSale ? (
            <GiftCardPurchaseForm slug={slug} />
          ) : (
            <>
              <p className="text-sm text-muted-foreground">
                Gift cards can’t be bought online yet. Contact the studio if you’d like to give one.
              </p>
              <Button asChild variant="outline" className="h-11 w-full">
                <Link to={`/s/${slug}`}>Back to the studio</Link>
              </Button>
            </>
          )}
        </CardContent>
      </Card>
    </main>
  );
}

function GiftCardPurchaseForm({ slug }: { slug: string | undefined }) {
  const { data: capabilities } = useGetPaymentCapabilitiesQuery();
  // Its country (with the currency) decides whether lek is shown next to euro amounts (Albanian EUR studios), and
  // its currency stands in until capabilities have answered. A cached public read.
  const { data: publicStudio } = useGetPublicStudioQuery(slug ?? "", { skip: !slug });
  const currency = capabilities?.currency ?? publicStudio?.currency;

  const [amount, setAmount] = useState<number>(50);
  const [purchaserEmail, setPurchaserEmail] = useState("");
  const [recipientEmail, setRecipientEmail] = useState("");
  const [amountError, setAmountError] = useState<string | null>(null);
  const [purchase, { isLoading, isSuccess }] = usePurchaseGiftCardMutation();

  async function handleSubmit() {
    if (!slug || !purchaserEmail) return;
    setAmountError(null);
    if (currency && !hasAtMostCurrencyMinorUnits(amount, currency)) {
      setAmountError(tooManyDecimalsMessage(currency));
      return;
    }
    const result = await purchase({
      studioSlug: slug,
      amount,
      purchaserEmail,
      recipientEmail: recipientEmail || null,
    });
    if ("data" in result) toast.success("Gift card purchase started — check your email to complete payment.");
    // The server's message when it has one (e.g. the 2,500 EUR card limit), else the generic text.
    else toast.error(extractErrorMessage(result.error, "Failed to start gift card purchase."));
  }

  if (isSuccess) {
    return (
      <p className="text-sm text-center text-muted-foreground py-4">
        Thanks! Check your email to finish paying for the gift card.
      </p>
    );
  }

  return (
    <>
      <div className="space-y-1.5">
        <Label>Amount{currency ? ` (${currencyLabel(currency)})` : ""}</Label>
        <div className="flex flex-wrap gap-2">
          {PRESET_AMOUNTS.map((preset) => (
            <Button
              key={preset} type="button" size="sm"
              variant={amount === preset ? "default" : "outline"}
              onClick={() => { setAmount(preset); setAmountError(null); }}
            >
              {currency
              ? <Money amount={preset} currency={currency}
                  studio={{ countryCode: publicStudio?.countryCode, currency }} />
              : preset}
            </Button>
          ))}
        </div>
        {currency ? (
          <MoneyInput
            currency={currency}
            value={amount}
            onChange={(e) => { setAmount(Number(e.target.value)); setAmountError(null); }}
          />
        ) : (
          <Input
            type="number" min="1" step="1" value={amount}
            onChange={(e) => setAmount(Number(e.target.value))}
          />
        )}
        {/* A typed amount gets its lek too, not just the preset buttons: every euro amount a client
            pays shows lek for Albanian EUR studios (docs/specs/spec-eur-with-lek-display-2026-10-26.md). */}
        {currency && amount > 0 && lekReferenceApplies(publicStudio?.countryCode, currency) && (
          <p className="text-xs text-muted-foreground">
            You pay <Money amount={amount} currency={currency}
              studio={{ countryCode: publicStudio?.countryCode, currency }} />
          </p>
        )}
        {amountError && <p className="text-xs text-destructive-text">{amountError}</p>}
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="gift-card-purchaser-email">Your email</Label>
        <Input id="gift-card-purchaser-email" type="email" value={purchaserEmail} onChange={(e) => setPurchaserEmail(e.target.value)} />
      </div>
      <div className="space-y-1.5">
        <Label htmlFor="gift-card-recipient-email">Recipient email (optional)</Label>
        <Input id="gift-card-recipient-email" type="email" value={recipientEmail} onChange={(e) => setRecipientEmail(e.target.value)} />
      </div>
      <Button className="w-full gap-1.5" disabled={isLoading || !purchaserEmail || amount <= 0} onClick={handleSubmit}>
        {isLoading && <Loader2 className="h-4 w-4 animate-spin" />}
        Buy gift card
      </Button>
    </>
  );
}
