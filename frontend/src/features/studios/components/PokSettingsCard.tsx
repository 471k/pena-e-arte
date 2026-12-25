import { useState } from "react";
import { CheckCircle2, CreditCard, Loader2 } from "lucide-react";
import { toast } from "sonner";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import {
  useConnectPokAccountMutation,
  useGetPaymentCapabilitiesQuery,
  useGetPokConnectionStatusQuery,
} from "@/features/payments/paymentsApi";
import { CardUnavailableReasons } from "@/features/payments/payment.types";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { PokDisconnectDialog } from "./PokDisconnectDialog";

/**
 * ADR-0001: every studio brings its own POK merchant account — there is no platform-level key.
 * keyId/keySecret go straight to this form's POST and are never shown again; only the connected
 * merchantId is displayed afterward. See docs/payments/ADR-0001-payment-providers.md.
 */
export function PokSettingsCard() {
  const { data: status, isLoading: statusLoading } = useGetPokConnectionStatusQuery();
  const { data: capabilities } = useGetPaymentCapabilitiesQuery();
  const [connect, { isLoading: isConnecting }] = useConnectPokAccountMutation();
  // The platform kill switch (go-live blocker C-13) is off: owners may still link their account,
  // but clients only see Cash until card deposits are switched on.
  const cardDepositsSwitchedOff =
    capabilities?.cardUnavailableReason === CardUnavailableReasons.ProviderDisabled;

  const [keyId, setKeyId] = useState("");
  const [keySecret, setKeySecret] = useState("");
  const [merchantId, setMerchantId] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [editing, setEditing] = useState(false);
  const [disconnectOpen, setDisconnectOpen] = useState(false);

  async function handleConnect() {
    setError(null);
    try {
      await connect({ keyId: keyId.trim(), keySecret: keySecret.trim(), merchantId: merchantId.trim() }).unwrap();
      setKeyId("");
      setKeySecret("");
      setMerchantId("");
      setEditing(false);
      toast.success("POK account connected.");
    } catch (err: unknown) {
      setError(extractErrorMessage(err, "Could not connect this POK account. Check your credentials and try again."));
    }
  }

  return (
    <Card data-tour="owner-pok-card" data-support-target="card-deposits-pok">
      <CardHeader>
        <CardTitle className="text-base flex items-center gap-2">
          <CreditCard className="h-4 w-4" /> Card deposits — POK
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-3">
        <p className="text-xs text-muted-foreground">
          Connect your studio's own POK merchant account to accept card deposits. Get your{" "}
          <code className="text-xs">keyId</code> / <code className="text-xs">keySecret</code> and
          merchant ID from your POK dashboard's API Keys section — we never generate these for you.
        </p>
        <p className="text-xs text-muted-foreground">
          POK only opens merchant accounts for businesses registered in Albania. If your studio
          isn't registered there, POK won't be able to approve an account for you — use Cash for
          deposits instead.
        </p>
        <p className="text-xs text-muted-foreground">
          Refunds are paid out of your POK Balance. An automatic withdrawal in POK that empties the
          Balance can leave it negative when a refund lands afterwards.
        </p>
        {cardDepositsSwitchedOff && (
          <p role="status" className="rounded-md border px-3 py-2 text-xs text-muted-foreground">
            Card deposits aren't switched on in TattooOS yet. You can link your POK account now —
            until card deposits go live, clients pay their deposit in cash.
          </p>
        )}

        {statusLoading && (
          <div className="flex items-center gap-2 text-sm text-muted-foreground py-2">
            <Loader2 className="h-4 w-4 animate-spin" /> Checking connection…
          </div>
        )}

        {!statusLoading && status?.connected && !editing && (
          <div className="rounded-md border px-3 py-3 space-y-2">
            <p className="flex items-center gap-2 text-sm font-medium text-success-text dark:text-green-400">
              <CheckCircle2 className="h-4 w-4" /> Connected
            </p>
            <p className="text-xs text-muted-foreground font-mono">Merchant ID: {status.merchantId}</p>
            <div className="flex flex-wrap gap-2">
              <SubscriptionGatedButton variant="outline" size="sm" onClick={() => setEditing(true)}>
                Reconnect / change account
              </SubscriptionGatedButton>
              <SubscriptionGatedButton
                variant="outline"
                size="sm"
                className="border-destructive/50 text-destructive-text hover:text-destructive-text"
                onClick={() => setDisconnectOpen(true)}
              >
                Disconnect POK
              </SubscriptionGatedButton>
            </div>
            <PokDisconnectDialog open={disconnectOpen} onOpenChange={setDisconnectOpen} status={status} />
          </div>
        )}

        {!statusLoading && (!status?.connected || editing) && (
          <div className="space-y-2">
            <div className="space-y-1">
              <Label htmlFor="pok-key-id">Key ID</Label>
              <Input id="pok-key-id" value={keyId} onChange={(e) => setKeyId(e.target.value)} autoComplete="off" />
            </div>
            <div className="space-y-1">
              <Label htmlFor="pok-key-secret">Key Secret</Label>
              <Input
                id="pok-key-secret" type="password" value={keySecret}
                onChange={(e) => setKeySecret(e.target.value)} autoComplete="off"
              />
            </div>
            <div className="space-y-1">
              <Label htmlFor="pok-merchant-id">Merchant ID</Label>
              <Input id="pok-merchant-id" value={merchantId} onChange={(e) => setMerchantId(e.target.value)} autoComplete="off" />
            </div>
            {error && <p className="text-xs text-destructive-text">{error}</p>}
            <div className="flex gap-2">
              <SubscriptionGatedButton
                size="sm"
                onClick={() => void handleConnect()}
                disabled={isConnecting || !keyId.trim() || !keySecret.trim() || !merchantId.trim()}
              >
                {isConnecting
                  ? <><Loader2 className="h-3.5 w-3.5 animate-spin mr-1.5" />Checking with POK…</>
                  : "Connect"}
              </SubscriptionGatedButton>
              {status?.connected && (
                <Button variant="outline" size="sm" onClick={() => setEditing(false)} disabled={isConnecting}>
                  Cancel
                </Button>
              )}
            </div>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
