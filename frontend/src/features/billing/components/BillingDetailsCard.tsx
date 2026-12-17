import { useCallback, useState } from "react";
import { FileText, Loader2, Pencil } from "lucide-react";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useEditBuffer } from "@/shared/hooks/useEditBuffer";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useGetBillingDetailsQuery, useUpdateBillingDetailsMutation } from "../billingApi";
import type { BillingDetailsResponse } from "../billing.types";
import { buyerIdLine, draftFrom, draftProblems, draftToRequest, type BillingDetailsDraft } from "../billingDetails";
import { BillingDetailsFields } from "./BillingDetailsFields";

export const BILLING_DETAILS_TITLE = "Business details for invoices";
export const BILLING_DETAILS_NEEDED =
  "Before your first payment, add your business details for the tax invoice: your NIPT, or your personal number if your studio has no NIPT.";

interface BillingDetailsCardProps {
  /** On the subscribe page: says the details are needed before paying. */
  beforePayment?: boolean;
}

/**
 * RUN17 (D1): the owner's business details for the tax invoice, on Billing and, before the first payment, on the
 * subscribe page. Saved details show as a summary with "Edit"; the first time, the form is open, started from the
 * studio's own name, address and NIPT. A saved personal number shows only its last three characters.
 */
export function BillingDetailsCard({ beforePayment = false }: BillingDetailsCardProps) {
  const { currentData: details, isLoading, isError, refetch } = useGetBillingDetailsQuery();
  const [save, { isLoading: saving }] = useUpdateBillingDetailsMutation();
  const [editing, setEditing] = useState(false);
  const [triedToSave, setTriedToSave] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);

  const formOpen = details !== undefined && (editing || !details.isComplete);
  const toForm = useCallback((d: BillingDetailsResponse): BillingDetailsDraft => draftFrom(d), []);
  const [draft, setDraft] = useEditBuffer(details, formOpen ? "billing-details" : undefined, toForm);

  if (isLoading) {
    return (
      <Card data-testid="billing-details-card">
        <CardContent className="p-5 space-y-3" aria-busy="true">
          <Skeleton className="h-4 w-48" />
          <Skeleton className="h-4 w-64" />
        </CardContent>
      </Card>
    );
  }

  if (isError || details === undefined) {
    return (
      <Card data-testid="billing-details-card">
        <CardContent className="p-5 space-y-2 text-sm" role="alert">
          <p className="font-medium">{BILLING_DETAILS_TITLE}</p>
          <p className="text-muted-foreground">Your business details couldn't be loaded.</p>
          <Button size="sm" variant="outline" onClick={() => void refetch()}>Try again</Button>
        </CardContent>
      </Card>
    );
  }

  const savedLast3 = details.idKind === "PersonalNumber" ? details.personalNumberLast3 : null;
  const problems = draft ? draftProblems(draft, savedLast3 !== null) : {};

  async function onSave() {
    if (!draft) return;
    setTriedToSave(true);
    setSaveError(null);
    if (Object.keys(draftProblems(draft, savedLast3 !== null)).length > 0) return;
    try {
      await save(draftToRequest(draft)).unwrap();
      toast.success("Business details saved.");
      setEditing(false);
      setTriedToSave(false);
    } catch (err) {
      setSaveError(extractErrorMessage(err, "Your business details weren't saved. Please try again."));
    }
  }

  function onCancel() {
    setEditing(false);
    setTriedToSave(false);
    setSaveError(null);
  }

  return (
    <Card data-testid="billing-details-card" data-tour="owner-billing-details">
      <CardContent className="p-5 space-y-3 text-sm">
        <div className="flex items-start justify-between gap-3">
          <p className="font-medium flex items-center gap-2">
            <FileText className="h-4 w-4" />
            {BILLING_DETAILS_TITLE}
          </p>
          {!formOpen && (
            <Button size="sm" variant="ghost" className="gap-1.5" onClick={() => setEditing(true)}>
              <Pencil className="h-3.5 w-3.5" />
              Edit
            </Button>
          )}
        </div>

        {!formOpen ? (
          <div className="space-y-0.5 text-muted-foreground" data-testid="billing-details-summary">
            <p className="text-foreground">{details.billingName}</p>
            <p>{details.addressLine}, {details.city}, {details.countryCode}</p>
            <p>{buyerIdLine(details)}</p>
            <p className="text-xs pt-1">
              Used on the tax invoice for each payment. A change applies to invoices not issued yet.
            </p>
          </div>
        ) : (
          draft && (
            <form
              noValidate
              onSubmit={(e) => { e.preventDefault(); void onSave(); }}
              className="space-y-3"
              aria-label={BILLING_DETAILS_TITLE}
            >
              {!details.isComplete && (
                <p className={beforePayment ? "text-foreground" : "text-muted-foreground"}>{BILLING_DETAILS_NEEDED}</p>
              )}
              <BillingDetailsFields
                idPrefix="billing-details"
                draft={draft}
                onChange={(patch) => setDraft((d) => (d ? { ...d, ...patch } : d))}
                problems={problems}
                showProblems={triedToSave}
                savedLast3={savedLast3}
                disabled={saving}
              />
              {saveError && <p role="alert" className="text-xs text-destructive-text">{saveError}</p>}
              <div className="flex gap-2">
                <Button type="submit" size="sm" disabled={saving} className="gap-1.5">
                  {saving && <Loader2 className="h-3.5 w-3.5 animate-spin" />}
                  Save details
                </Button>
                {details.isComplete && (
                  <Button type="button" size="sm" variant="ghost" onClick={onCancel} disabled={saving}>Cancel</Button>
                )}
              </div>
            </form>
          )
        )}
      </CardContent>
    </Card>
  );
}
