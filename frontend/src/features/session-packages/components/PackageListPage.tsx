import { useState } from "react";
import { toast } from "sonner";
import { Package as PackageIcon, Plus, Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { MoneyInput, hasAtMostCurrencyMinorUnits, tooManyDecimalsMessage } from "@/shared/components/ui/money-input";
import { Label } from "@/shared/components/ui/label";
import { Badge } from "@/shared/components/ui/badge";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  Dialog, DialogContent, DialogHeader, DialogTitle, DialogFooter, DialogTrigger,
} from "@/shared/components/ui/dialog";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { currencyLabel } from "@/shared/utils/formatCurrency";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { useGiftCardAndPackageSales } from "@/features/payments/useGiftCardAndPackageSales";
import { useGetPackagesQuery, useCreatePackageMutation, useUpdatePackageMutation } from "../packagesApi";
import type { PackageResponse } from "../packages.types";
import { Money } from "@/shared/components/Money";

function NewPackageDialog() {
  const [createPackage, { isLoading }] = useCreatePackageMutation();
  const { currency } = useStudioCurrency();
  const [open, setOpen] = useState(false);
  const [name, setName] = useState("");
  const [sessionCount, setSessionCount] = useState("");
  const [price, setPrice] = useState("");
  const [priceError, setPriceError] = useState<string | null>(null);

  async function handleSubmit() {
    if (!name || !sessionCount || !price) return;
    setPriceError(null);
    if (currency && !hasAtMostCurrencyMinorUnits(Number(price), currency)) {
      setPriceError(tooManyDecimalsMessage(currency));
      return;
    }
    const result = await createPackage({
      name, sessionCount: Number(sessionCount), price: Number(price), isActive: true,
    });
    if ("data" in result) {
      toast.success("Package created.");
      setOpen(false);
      setName(""); setSessionCount(""); setPrice("");
    } else {
      toast.error("Failed to create package.");
    }
  }

  return (
    <Dialog open={open} onOpenChange={setOpen}>
      <DialogTrigger asChild>
        <Button size="sm" className="gap-1.5" data-support-target="new-package"><Plus className="h-3.5 w-3.5" />New package</Button>
      </DialogTrigger>
      <DialogContent>
        <DialogHeader><DialogTitle>New package</DialogTitle></DialogHeader>
        <div className="space-y-3 py-2">
          <div className="space-y-1.5">
            <Label htmlFor="package-name">Name</Label>
            <Input id="package-name" placeholder="e.g. 5-Session Sleeve Package" value={name} onChange={(e) => setName(e.target.value)} />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="package-sessions">Sessions</Label>
            <Input id="package-sessions" type="number" min="1" step="1" value={sessionCount} onChange={(e) => setSessionCount(e.target.value)} />
          </div>
          <div className="space-y-1.5">
            <Label htmlFor="package-price">Price{currency ? ` (${currencyLabel(currency)})` : ""}</Label>
            {currency ? (
              <MoneyInput
                id="package-price"
                currency={currency}
                value={price}
                onChange={(e) => { setPrice(e.target.value); setPriceError(null); }}
              />
            ) : (
              <Input id="package-price" type="number" min="0.01" step="0.01" value={price} onChange={(e) => setPrice(e.target.value)} />
            )}
            {priceError && <p className="text-xs text-destructive-text">{priceError}</p>}
          </div>
        </div>
        <DialogFooter>
          <Button onClick={handleSubmit} disabled={isLoading || !name || !sessionCount || !price} className="gap-1.5">
            {isLoading && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
            Create package
          </Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>
  );
}

/** Owner-only package management — same list+create+edit shape as the deposit rules page. While packages aren't sold
 * online (C-3) it isn't in the menu; opened by address it says so, keeps the list and its status toggle, and offers no
 * "New package". */
export function PackageListPage() {
  useDocumentMeta({ title: "Packages — TattooOS", canonical: "/packages" });

  const { data: packages, isLoading, isError } = useGetPackagesQuery();
  const [updatePackage] = useUpdatePackageMutation();
  const { currency } = useStudioCurrency();
  const { onSale, isLoading: isLoadingSales } = useGiftCardAndPackageSales();
  const notOnSale = !isLoadingSales && !onSale;

  async function toggleActive(id: string, current: PackageResponse) {
    const result = await updatePackage({
      id,
      body: { name: current.name, sessionCount: current.sessionCount, price: current.price, isActive: !current.isActive },
    });
    if (!("data" in result)) toast.error("Failed to update package.");
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <PackageIcon className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Packages</span>
        </div>
        {onSale && <NewPackageDialog />}
      </header>

      <main className="max-w-2xl mx-auto px-4 py-6 space-y-2">
        {notOnSale && (
          <p role="note" className="rounded-lg border bg-muted/40 p-3 text-sm text-muted-foreground">
            Clients can’t buy packages online yet, so nothing here is on sale.
          </p>
        )}

        {isLoading && (
          <div className="space-y-3" aria-label="Loading packages">
            {Array.from({ length: 3 }).map((_, i) => <Skeleton key={i} className="h-16 w-full rounded-lg" />)}
          </div>
        )}

        {isError && (
          <p className="text-center text-sm text-destructive-text py-16">Failed to load packages.</p>
        )}

        {!isLoading && !isError && packages?.length === 0 && (
          <div className="flex flex-col items-center gap-2 py-20 text-center">
            <PackageIcon className="h-10 w-10 text-muted-foreground/50" />
            <p className="text-sm font-medium text-foreground">No packages yet</p>
            {onSale && (
              <p className="text-xs text-muted-foreground">
                Create a prepaid multi-session bundle for clients to purchase.
              </p>
            )}
          </div>
        )}

        {!isLoading && !isError && packages?.map((pkg) => (
          <div key={pkg.id} className="flex items-center justify-between gap-3 rounded-lg border p-3">
            <div>
              <p className="text-sm font-medium">{pkg.name}</p>
              <p className="text-xs text-muted-foreground">
                {pkg.sessionCount} sessions — {currency ? <Money amount={pkg.price} currency={currency} /> : pkg.price}
              </p>
            </div>
            {/* A real button (it was a role="button" badge that Tab couldn't reach). Its name keeps the visible
                status word and says what pressing it does. */}
            <button
              type="button"
              aria-label={`${pkg.name} is ${pkg.isActive ? "Active" : "Inactive"}. ${pkg.isActive ? "Deactivate" : "Activate"}`}
              onClick={() => toggleActive(pkg.id, pkg)}
              className="rounded-md focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
            >
              <Badge variant="outline" className={cnActive(pkg.isActive)}>
                {pkg.isActive ? "Active" : "Inactive"}
              </Badge>
            </button>
          </div>
        ))}
      </main>
    </div>
  );
}

function cnActive(active: boolean): string {
  return active
    ? "border-green-300 bg-green-100 text-green-800 cursor-pointer"
    : "border-slate-300 bg-slate-100 text-slate-800 cursor-pointer";
}
