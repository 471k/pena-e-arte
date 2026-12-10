import { useState } from "react";
import { toast } from "sonner";
import { Archive, CheckCircle, CircleDashed, Loader2, ShieldCheck } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { useGetPokPlansQuery, useGetPokProvisionPreviewQuery, useProvisionPokPlansMutation } from "@/features/billing/billingApi";
import type { PokProvisionResultResponse } from "@/features/billing/billing.types";
import { AUDIT_ACTIONS, makeReceipt, useReportReceipt } from "./receipts";

/**
 * W1 S2: the POK plans of the active POK business (merchant shown by its 8-character prefix only). Lists the 12 plans
 * TattooOS sells and creates the missing ones. Safe to re-run. There is deliberately no archive button: archiving a
 * POK plan nobody subscribed to deletes it. W2: plans made earlier that are no longer sold (the founding plans) are
 * listed after them as retired, kept for history; they never count as missing. HLP (RUN6): the confirmation asks the
 * server what the run would do (GET .../provision-preview) and counts only the plans it would really create; a plan POK
 * already has is listed separately as linked (it gets a new webhook secret). With nothing missing the button says so.
 */
export function PokPlansPanel() {
  const { data, isLoading, isError } = useGetPokPlansQuery();
  const [provision, { isLoading: provisioning }] = useProvisionPokPlansMutation();
  const [confirming, setConfirming] = useState(false);
  const [result, setResult] = useState<PokProvisionResultResponse | null>(null);
  const reportReceipt = useReportReceipt();
  // Fetched only while the confirmation is open, and fresh each time it opens (POK's side can change meanwhile).
  const preview = useGetPokProvisionPreviewQuery(undefined, { skip: !confirming, refetchOnMountOrArgChange: true });

  const catalogue = data?.plans.filter((p) => p.state !== "Retired") ?? [];
  const missing = catalogue.filter((p) => p.state === "Missing").length;
  const provisioned = catalogue.length - missing;

  async function handleProvision() {
    try {
      const outcome = await provision().unwrap();
      setResult(outcome);
      setConfirming(false);
      if (!outcome.stopped) {
        reportReceipt(makeReceipt(
          `POK plans provisioned: ${outcome.created} created, ${outcome.alreadyThere} already there.`,
          AUDIT_ACTIONS.pokPlansProvisioned,
        ));
      }
    } catch (err: unknown) {
      setConfirming(false);
      toast.error(extractErrorMessage(err, "Failed to provision POK plans."));
    }
  }

  return (
    <section aria-labelledby="pok-plans-heading" className="mt-10 space-y-3">
      <div className="flex items-start justify-between gap-4">
        <div className="space-y-1">
          <h2 id="pok-plans-heading" className="text-base font-semibold flex items-center gap-2">
            <ShieldCheck className="h-4 w-4" />
            POK plans
          </h2>
          <p className="text-xs text-muted-foreground max-w-prose">
            The card plans studios buy through POK, on the POK business this environment uses. Card checkout uses
            them when billing runs on POK
            {data ? <> (now: <strong>{data.billingProvider === "Pok" ? "POK" : "none: paid plans can't be bought here"}</strong>)</> : null}.
          </p>
        </div>
      </div>

      {isLoading && <Skeleton className="h-40 w-full" />}
      {isError && <p className="text-sm text-destructive-text">Failed to load the POK plans.</p>}

      {data && !data.isConfigured && (
        <Card>
          <CardContent className="p-4 text-sm text-muted-foreground">
            No POK business is set up for subscriptions in this environment, so there is nothing to provision.
          </CardContent>
        </Card>
      )}

      {data?.isConfigured && (
        <Card>
          <CardContent className="p-4 space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-sm">
                POK business <span className="font-mono">{data.merchantPrefix}</span>
                <span className="text-muted-foreground"> · {provisioned} of {catalogue.length} provisioned</span>
              </p>
              {!confirming && (
                <Button size="sm" disabled={missing === 0 || provisioning} onClick={() => setConfirming(true)}>
                  {missing === 0 ? "Nothing to provision" : "Provision missing plans"}
                </Button>
              )}
            </div>

            {confirming && (
              <div className="rounded-md border border-warning-text/40 p-3 space-y-2 text-xs">
                {preview.isFetching ? (
                  <p role="status" className="inline-flex items-center gap-1.5 text-muted-foreground">
                    <Loader2 className="h-3 w-3 animate-spin" aria-hidden="true" />
                    Checking which plans POK business <span className="font-mono">{data.merchantPrefix}</span> already has…
                  </p>
                ) : preview.isError || !preview.data ? (
                  <div role="alert" className="space-y-1">
                    <p className="text-destructive-text">
                      {extractErrorMessage(preview.error, "Couldn't read the plans already on POK.")} Provisioning stops
                      in that case too, so nothing can be created until POK answers.
                    </p>
                    <Button size="sm" variant="outline" className="h-7 px-2 text-xs" onClick={() => void preview.refetch()}>
                      Try again
                    </Button>
                  </div>
                ) : preview.data.toCreate + preview.data.toLink === 0 ? (
                  <p>Nothing to provision: every plan is already recorded.</p>
                ) : (
                  <>
                    <p data-testid="provision-preview-counts">
                      <strong>{preview.data.toCreate} live plan{preview.data.toCreate === 1 ? "" : "s"} will be created</strong>
                      {" "}on POK business <span className="font-mono">{data.merchantPrefix}</span>
                      {preview.data.toLink > 0 && (
                        <>, and <strong>{preview.data.toLink} already exist{preview.data.toLink === 1 ? "s" : ""} on POK and will be linked</strong> (each gets a new webhook secret)</>
                      )}
                      . The retry policy is set first (days 1, 3 and 7, then unpaid). Nothing is archived or deleted.
                    </p>
                    {preview.data.toLink > 0 && (
                      <ul aria-label="Plans that will be linked" className="list-disc pl-4 text-muted-foreground">
                        {preview.data.items.filter((i) => i.action === "link").map((i) => (
                          <li key={`${i.name}-${i.currency}-${i.interval}`}>
                            {i.name} ({i.currency}) · POK plan <span className="font-mono">{i.pokPlanIdPrefix}</span>
                          </li>
                        ))}
                      </ul>
                    )}
                  </>
                )}
                <div className="flex items-center gap-2">
                  <Button size="sm" className="h-7 px-2 text-xs"
                          disabled={provisioning || preview.isFetching || preview.isError || !preview.data || preview.data.toCreate + preview.data.toLink === 0}
                          onClick={handleProvision}>
                    {provisioning ? <Loader2 className="h-3 w-3 animate-spin" />
                      : preview.data && preview.data.toCreate === 0 && preview.data.toLink > 0 ? "Yes, link them" : "Yes, create them"}
                  </Button>
                  <Button size="sm" variant="ghost" className="h-7 px-2 text-xs" disabled={provisioning} onClick={() => setConfirming(false)}>
                    Cancel
                  </Button>
                </div>
              </div>
            )}

            {result?.stopped && (
              <div role="alert" className="rounded-md border border-destructive-text/40 p-3 space-y-1 text-xs">
                <p className="font-medium text-destructive-text">Provisioning stopped.</p>
                {result.dunning.mismatch ? (
                  <p>POK's retry policy read back differently ({result.dunning.mismatch}), so no plan was created.</p>
                ) : (
                  result.items.filter((i) => i.outcome === "failed").map((i) => (
                    <p key={`${i.name}-${i.currency}`}>
                      {i.name} ({i.currency}){i.pokPlanIdPrefix ? <> · POK plan <span className="font-mono">{i.pokPlanIdPrefix}</span></> : null}: {i.error}
                    </p>
                  ))
                )}
                <p className="text-muted-foreground">
                  {result.created} created before it stopped. Fix the cause and run it again: it skips what exists.
                </p>
              </div>
            )}

            <table className="w-full text-xs">
              <caption className="sr-only">POK plans and their state</caption>
              <thead>
                <tr className="text-left text-muted-foreground">
                  <th scope="col" className="py-1 font-medium">Plan</th>
                  <th scope="col" className="py-1 font-medium">Price</th>
                  <th scope="col" className="py-1 font-medium">State</th>
                </tr>
              </thead>
              <tbody>
                {data.plans.map((p) => (
                  <tr key={`${p.name}-${p.currency}-${p.interval}-${p.state}`} className="border-t border-border/40">
                    <td className="py-1.5 pr-2">
                      {p.name}
                      {/* W1 S5a: the launch-offer plans, so the admin tells the 24 rows apart at a glance. */}
                      {p.isLaunchOffer && (
                        <span className="ml-1.5 inline-block rounded-full border border-primary px-1.5 py-0.5 text-[10px] font-medium text-link">
                          Launch offer
                        </span>
                      )}
                    </td>
                    <td className="py-1.5 pr-2 font-mono whitespace-nowrap">
                      {formatCurrency(p.amount, p.currency)}{p.interval === "Yearly" ? "/yr" : "/mo"}
                    </td>
                    <td className="py-1.5">
                      {p.state === "Provisioned" ? (
                        <span className="inline-flex items-center gap-1 text-success-text">
                          <CheckCircle className="h-3 w-3" aria-hidden="true" />
                          Provisioned <span className="font-mono text-muted-foreground">{p.pokPlanIdPrefix}</span>
                        </span>
                      ) : p.state === "Retired" ? (
                        <span className="inline-flex items-center gap-1 text-muted-foreground">
                          <Archive className="h-3 w-3" aria-hidden="true" />
                          {p.isFounding ? "Founding (retired, kept for history)" : "Retired (kept for history)"}
                          {p.pokPlanIdPrefix ? <span className="font-mono">{p.pokPlanIdPrefix}</span> : null}
                        </span>
                      ) : (
                        <span className="inline-flex items-center gap-1 text-muted-foreground">
                          <CircleDashed className="h-3 w-3" aria-hidden="true" />
                          Missing
                        </span>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </CardContent>
        </Card>
      )}
    </section>
  );
}
