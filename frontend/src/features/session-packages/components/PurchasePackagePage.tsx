import { Link } from "react-router-dom";
import { toast } from "sonner";
import { Package as PackageIcon, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { Money } from "@/shared/components/Money";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { useGetPaymentCapabilitiesQuery } from "@/features/payments/paymentsApi";
import { useGiftCardAndPackageSales } from "@/features/payments/useGiftCardAndPackageSales";
import { useAppDispatch } from "@/app/hooks";
import { toastIfEmailNotConfirmed } from "@/features/auth/confirmEmailToast";
import { useGetPackagesQuery, usePurchasePackageMutation } from "../packagesApi";

/** Client package purchase. Packages aren't sold online until their payment step exists (C-3:
 * Payments:GiftCardAndPackageSalesEnabled, off everywhere), so today the page says so and asks for no package list.
 * A package a client already owns is used from the booking form ("Use a package"), which this doesn't touch. */
export function PurchasePackagePage() {
  const { onSale, isLoading: isLoadingSales } = useGiftCardAndPackageSales();
  useDocumentMeta({ title: onSale ? "Buy a Package — TattooOS" : "Packages — TattooOS", canonical: "/packages/buy" });

  const { data: packages, isLoading: isLoadingPackages } = useGetPackagesQuery(undefined, { skip: !onSale });
  const { data: capabilities } = useGetPaymentCapabilitiesQuery();
  const isLoading = isLoadingSales || isLoadingPackages;
  const currency = capabilities?.currency;
  // With the currency, the studio's country decides whether lek is shown next to euro (AL + EUR).
  const { countryCode } = useStudioCurrency();
  const dispatch = useAppDispatch();
  const [purchase, { isLoading: isPurchasing }] = usePurchasePackageMutation();

  const activePackages = packages?.filter((p) => p.isActive) ?? [];

  async function handlePurchase(packageId: string) {
    const result = await purchase({ packageId });
    if ("data" in result) toast.success("Package purchase started — check your email to complete payment.");
    // The server's message when it has one (e.g. the 2,500 EUR card limit), else the generic text.
    else if (!toastIfEmailNotConfirmed(dispatch, result.error)) toast.error(extractErrorMessage(result.error, "Failed to start package purchase."));
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <PackageIcon className="h-5 w-5" />
        <span className="font-semibold tracking-tight">{onSale ? "Buy a Package" : "Packages"}</span>
      </header>

      <main className="max-w-2xl mx-auto px-4 py-6 space-y-4">
        {!isLoading && !onSale && (
          <div className="flex flex-col items-center gap-4 py-16 text-center">
            <PackageIcon className="h-10 w-10 text-muted-foreground" aria-hidden="true" />
            <p className="text-sm text-muted-foreground">
              Packages can’t be bought online yet. Ask your studio about paying for several sessions.
            </p>
            <Button asChild variant="outline" className="h-11">
              <Link to="/my-studios">Back to my studios</Link>
            </Button>
          </div>
        )}

        {isLoading && (
          <div className="space-y-3" aria-label="Loading packages">
            {Array.from({ length: 3 }).map((_, i) => <Skeleton key={i} className="h-20 w-full rounded-lg" />)}
          </div>
        )}

        {!isLoading && onSale && activePackages.length === 0 && (
          <p className="text-sm text-muted-foreground text-center py-16">
            No packages are available for purchase right now.
          </p>
        )}

        {!isLoading && onSale && activePackages.map((pkg) => (
          <Card key={pkg.id}>
            <CardHeader>
              <CardTitle className="text-base">{pkg.name}</CardTitle>
            </CardHeader>
            <CardContent className="flex items-center justify-between">
              <p className="text-sm text-muted-foreground">{pkg.sessionCount} sessions</p>
              <div className="flex items-center gap-3">
                <span className="font-semibold">
                  {currency ? <Money amount={pkg.price} currency={currency} studio={{ countryCode, currency }} /> : pkg.price}
                </span>
                <Button size="sm" disabled={isPurchasing} onClick={() => handlePurchase(pkg.id)} className="gap-1.5">
                  {isPurchasing && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                  Buy
                </Button>
              </div>
            </CardContent>
          </Card>
        ))}
      </main>
    </div>
  );
}
