import { useState } from "react";
import { Loader2 } from "lucide-react";
import { toast } from "sonner";
import {
  AlertDialog,
  AlertDialogCancel,
  AlertDialogContent,
  AlertDialogDescription,
  AlertDialogFooter,
  AlertDialogHeader,
  AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import { Button } from "@/shared/components/ui/button";
import { useDisconnectPokAccountMutation } from "@/features/payments/paymentsApi";
import {
  DisconnectPokErrorCodes,
  type DisconnectPokErrorBody,
  type PokConnectionStatusResponse,
} from "@/features/payments/payment.types";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";

interface Props {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  status: PokConnectionStatusResponse;
}

function plural(count: number, one: string, many: string) {
  return count === 1 ? one : many.replace("{n}", String(count));
}

function errorBody(err: unknown): DisconnectPokErrorBody | null {
  if (typeof err === "object" && err !== null && "data" in err) {
    const data = (err as { data: unknown }).data;
    if (typeof data === "object" && data !== null && "message" in data) return data as DisconnectPokErrorBody;
  }
  return null;
}

/**
 * "Disconnect POK": says what stops (card deposits; clients pay in cash), what the server counted (payments still in
 * progress block it; paid card payments POK can still refund move to POK Business; saved client cards are removed),
 * and that the API key should be deleted in POK Business too. The server enforces the same counts: a refundable count
 * that changed while the dialog was open comes back as a 409 with the new numbers, shown here for a second confirm.
 */
export function PokDisconnectDialog({ open, onOpenChange, status }: Props) {
  const [disconnect, { isLoading }] = useDisconnectPokAccountMutation();
  // Newer counts from the server's 409, when they changed after the status was read.
  const [serverCounts, setServerCounts] = useState<{ refundable: number; savedCards: number } | null>(null);
  const [inProgress, setInProgress] = useState<number | null>(null);
  const [error, setError] = useState<string | null>(null);

  const paymentsInProgress = inProgress ?? status.paymentsInProgress ?? 0;
  const refundable = serverCounts?.refundable ?? status.refundableCardPayments ?? 0;
  const savedCards = serverCounts?.savedCards ?? status.savedClientCards ?? 0;
  const blocked = paymentsInProgress > 0;

  function reset() {
    setServerCounts(null);
    setInProgress(null);
    setError(null);
  }

  async function handleDisconnect() {
    setError(null);
    try {
      await disconnect({ confirmRefundableCount: refundable > 0 ? refundable : undefined }).unwrap();
      toast.success("POK disconnected. Clients now pay deposits in cash.");
      reset();
      onOpenChange(false);
    } catch (err: unknown) {
      const body = errorBody(err);
      if (body?.code === DisconnectPokErrorCodes.PaymentsInProgress) {
        setInProgress(body.inProgressCount ?? 1);
        return;
      }
      if (body?.code === DisconnectPokErrorCodes.ConfirmationRequired) {
        setServerCounts({ refundable: body.refundableCount ?? 0, savedCards: body.savedCardCount ?? 0 });
        setError("The numbers changed since you opened this. Check them and confirm again.");
        return;
      }
      setError(extractErrorMessage(err, "Could not disconnect POK. Nothing was changed. Try again."));
    }
  }

  return (
    <AlertDialog
      open={open}
      onOpenChange={(next) => {
        if (!next) reset();
        onOpenChange(next);
      }}
    >
      <AlertDialogContent>
        <AlertDialogHeader>
          <AlertDialogTitle>Disconnect POK?</AlertDialogTitle>
          <AlertDialogDescription>
            Clients can no longer pay deposits by card at your studio: they pay in cash. Your keys are deleted from
            TattooOS. Delete the API key in POK Business too.
          </AlertDialogDescription>
        </AlertDialogHeader>

        <div className="space-y-2 text-sm">
          {blocked && (
            <p role="alert" className="rounded-md border border-destructive/50 px-3 py-2 text-destructive-text">
              {plural(
                paymentsInProgress,
                "You have 1 card payment still in progress. Finish or cancel it before disconnecting POK.",
                "You have {n} card payments still in progress. Finish or cancel them before disconnecting POK.",
              )}
            </p>
          )}
          {!blocked && refundable > 0 && (
            <p className="rounded-md border px-3 py-2">
              {plural(
                refundable,
                "After disconnecting, this card payment can only be refunded from POK Business, not from TattooOS.",
                "After disconnecting, these {n} card payments can only be refunded from POK Business, not from TattooOS.",
              )}
            </p>
          )}
          {!blocked && savedCards > 0 && (
            <p className="rounded-md border px-3 py-2">
              {plural(savedCards, "1 saved client card will be removed.", "{n} saved client cards will be removed.")}
            </p>
          )}
          {error && (
            <p role="alert" className="text-destructive-text">
              {error}
            </p>
          )}
        </div>

        <AlertDialogFooter>
          <AlertDialogCancel disabled={isLoading}>Cancel</AlertDialogCancel>
          <Button
            variant="destructive"
            onClick={() => void handleDisconnect()}
            disabled={isLoading || blocked}
          >
            {isLoading ? <><Loader2 className="h-3.5 w-3.5 animate-spin mr-1.5" />Disconnecting…</> : "Disconnect"}
          </Button>
        </AlertDialogFooter>
      </AlertDialogContent>
    </AlertDialog>
  );
}
