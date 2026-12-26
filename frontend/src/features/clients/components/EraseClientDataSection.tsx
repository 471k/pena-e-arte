import { useState } from "react";
import { toast } from "sonner";
import { AlertTriangle, Loader2, ShieldAlert } from "lucide-react";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogFooter,
  DialogHeader,
  DialogTitle,
} from "@/shared/components/ui/dialog";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel,
  AlertDialogContent, AlertDialogDescription, AlertDialogFooter,
  AlertDialogHeader, AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import { useRequestDataErasureMutation, useCancelDataErasureMutation } from "../clientsApi";

/** With large text on a small phone a label takes two lines, as a Button's `wrapLabel` does. */
const WRAPS = "h-auto min-h-10 whitespace-normal";

interface EraseClientDataSectionProps {
  clientId: string;
  clientName: string;
  erasureRequestedAt: string | null;
}

function formatDate(iso: string): string {
  return new Date(iso).toLocaleDateString("en-GB", {
    day: "numeric", month: "short", year: "numeric",
  });
}

// Owner/support-initiated "erase this client's data" (GDPR Art. 17) — for honoring a deletion
// request that came in by phone/email, or for a walk-in client without their own account.
// Guarded by typing the client's full name so it can't be triggered against the wrong client
// by accident. Mirrors DeleteAccountSection's self-service flow.
export function EraseClientDataSection({
  clientId,
  clientName,
  erasureRequestedAt,
}: EraseClientDataSectionProps) {
  const [open, setOpen] = useState(false);
  const [confirmText, setConfirmText] = useState("");
  const [cancelConfirmOpen, setCancelConfirmOpen] = useState(false);
  const [eraseData, { isLoading }] = useRequestDataErasureMutation();
  const [cancelErasure, { isLoading: isCancelling }] = useCancelDataErasureMutation();

  async function handleCancelErasure() {
    const result = await cancelErasure(clientId);
    if ("error" in result) {
      toast.error("Couldn't cancel the erasure request. Please try again or contact support.");
    } else {
      toast.success("Erasure request cancelled — the client's data and login have been restored.");
    }
    setCancelConfirmOpen(false);
  }

  if (erasureRequestedAt) {
    return (
      <>
        <Card className="border-destructive/40">
          <CardContent className="flex items-start gap-2 p-4">
            <ShieldAlert className="h-4 w-4 shrink-0 text-destructive mt-0.5" />
            <div className="min-w-0 flex-1 space-y-2">
              <p className="text-xs text-muted-foreground">
                Data erasure requested on {formatDate(erasureRequestedAt)}. This client&apos;s
                profile, forms, tattoo records, booking photos, messages and team notes are being permanently deleted.
              </p>
              <Button
                variant="outline"
                size="sm"
                wrapLabel
                className="min-h-7 py-1 text-xs"
                onClick={() => setCancelConfirmOpen(true)}
              >
                Cancel erasure request
              </Button>
            </div>
          </CardContent>
        </Card>

        <AlertDialog open={cancelConfirmOpen} onOpenChange={setCancelConfirmOpen}>
          <AlertDialogContent className="max-h-[100dvh] overflow-y-auto">
            <AlertDialogHeader>
              <AlertDialogTitle>Cancel the erasure request for {clientName}?</AlertDialogTitle>
              <AlertDialogDescription>
                {/* TODO(marketing): the sentence about requests, here and in the question above. */}
                Their profile, consent and intake forms, tattoo records, booking photos, messages and team
                notes are restored, and their login (if any) is
                re-enabled. Requests they sent from Help that are already deleted don&apos;t come back.
                Use this if the erasure was requested by mistake, or the client
                changed their mind during the grace period.
              </AlertDialogDescription>
            </AlertDialogHeader>
            <AlertDialogFooter>
              <AlertDialogCancel disabled={isCancelling} className={WRAPS}>Keep erasure scheduled</AlertDialogCancel>
              <AlertDialogAction onClick={handleCancelErasure} disabled={isCancelling} className={WRAPS}>
                {isCancelling ? (
                  <>
                    <Loader2 className="mr-2 h-4 w-4 animate-spin" />
                    Cancelling…
                  </>
                ) : (
                  "Cancel erasure request"
                )}
              </AlertDialogAction>
            </AlertDialogFooter>
          </AlertDialogContent>
        </AlertDialog>
      </>
    );
  }

  async function handleConfirm() {
    const result = await eraseData(clientId);
    if ("data" in result) {
      toast.success("Client data has been scheduled for deletion.");
      setOpen(false);
    } else {
      toast.error("Couldn't erase this client's data. Please try again or contact support.");
    }
  }

  return (
    <Card className="border-destructive/40">
      <CardContent className="space-y-3 p-4">
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-destructive" />
          <h3 className="text-sm font-medium text-destructive-text">Erase client data</h3>
        </div>
        <p className="text-xs text-muted-foreground">
          Permanently delete this client&apos;s profile, body map, consent and intake forms, tattoo
          records, booking photos, messages and team notes — e.g. to
          honor a deletion request received by phone or email. If they have a login, it&apos;s
          disabled immediately. Data is permanently deleted after a 30-day grace period. This
          cannot be undone.
        </p>
        <Button variant="destructive" size="sm" wrapLabel onClick={() => setOpen(true)}>
          Erase client data
        </Button>
      </CardContent>

      <Dialog
        open={open}
        onOpenChange={(next) => {
          setOpen(next);
          if (!next) setConfirmText("");
        }}
      >
        {/* Taller than a small phone's window with large text, so it scrolls. */}
        <DialogContent className="max-h-[100dvh] overflow-y-auto">
          <DialogHeader>
            <DialogTitle>Erase {clientName}&apos;s data?</DialogTitle>
            <DialogDescription>
              Their profile, body map, consent and intake forms, tattoo records, booking photos, messages and team
              notes are permanently deleted after a 30-day grace period, and their login (if any) is disabled immediately. Requests they
              sent to your studio from Help are deleted after 7 days, even if you cancel later. This cannot be undone.
            </DialogDescription>
          </DialogHeader>

          <div className="space-y-1.5">
            <Label htmlFor="confirm-erase-client">
              Type <span className="font-semibold">{clientName}</span> to confirm
            </Label>
            <Input
              id="confirm-erase-client"
              value={confirmText}
              onChange={(e) => setConfirmText(e.target.value)}
              autoComplete="off"
              disabled={isLoading}
            />
          </div>

          <DialogFooter>
            <Button variant="outline" wrapLabel onClick={() => setOpen(false)} disabled={isLoading}>
              Cancel
            </Button>
            <Button
              variant="destructive"
              wrapLabel
              onClick={handleConfirm}
              disabled={isLoading || confirmText !== clientName}
            >
              {isLoading ? (
                <>
                  <Loader2 className="mr-2 h-4 w-4 animate-spin" />
                  Erasing…
                </>
              ) : (
                "Erase client data"
              )}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Card>
  );
}
