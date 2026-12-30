import { useState } from "react";
import { toast } from "sonner";
import { AlertTriangle, Download, Loader2 } from "lucide-react";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { logout } from "@/features/auth/authSlice";
import { useLeaveThen } from "@/shared/hooks/useLeaveThen";
import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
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
import { useRequestMyDataErasureMutation } from "../clientsApi";

const CONFIRM_WORD = "DELETE";
// The page can't tell who left their only studio from who never had one, so the last sentence is for them (TODO(marketing)).
const WITHOUT_STUDIO = "Your account and everything in it are deleted right away. This cannot be undone. "
  + "If you left a studio before, your account closes right away and that studio's records about you are deleted after 30 days.";

// Client self-service "delete my account" (GDPR Art. 17). Deliberately guarded by a
// type-to-confirm dialog so it can't be triggered accidentally.
// EXPORT-WITHOUT-STUDIO (25 Dec 2026): someone who belongs to no studio is deleted at once. The 30 days are there for a studio
// that takes an erasure back, and here is none.
export function DeleteAccountSection({ withoutStudio = false }: { withoutStudio?: boolean }) {
  const [open, setOpen] = useState(false);
  const [confirmText, setConfirmText] = useState("");
  const [exporting, setExporting] = useState(false);
  const [eraseAccount, { isLoading }] = useRequestMyDataErasureMutation();
  const dispatch = useAppDispatch();
  const leaveThen = useLeaveThen();
  const { token, tenantId } = useAppSelector((s) => s.auth);

  async function handleExport() {
    setExporting(true);
    try {
      await downloadAuthenticatedFile("clients/me/export", "my-data-export.json", token, tenantId);
    } catch {
      toast.error("Couldn't export your data. Please try again.");
    } finally {
      setExporting(false);
    }
  }

  async function handleConfirm() {
    const result = await eraseAccount();
    if ("data" in result) {
      toast.success(withoutStudio ? "Your account is deleted." : "Your account data has been scheduled for deletion.");
      setOpen(false);
      // To Discover, signed out once this page is gone (LEAVE-LANDS-ON-DISCOVER, useLeaveThen says why).
      await leaveThen("/discover", () => { dispatch(logout()); });
    } else {
      const fallback: string = "Couldn't delete your account. Please try again or contact support.";
      // Without a studio the server says when a file held everything back, and that trying again helps.
      toast.error(withoutStudio ? extractErrorMessage(result.error, fallback) : fallback);
    }
  }

  return (
    <Card className="border-destructive/40">
      <CardContent className="space-y-3 p-4">
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-destructive" />
          <h3 className="text-sm font-medium text-destructive-text">Delete my account</h3>
        </div>
        <p className="text-xs text-muted-foreground">
          {withoutStudio ? WITHOUT_STUDIO : (
            <>
              Permanently delete your account and personal data (your profile, body map, consent and
              intake forms, tattoo records, booking photos and messages). You&apos;re signed out immediately and can&apos;t log back in; your data is then
              permanently deleted after a 30-day grace period. This cannot be undone.
            </>
          )}
        </p>
        <div className="flex flex-wrap items-center gap-2">
          <Button
            variant="outline"
            size="sm"
            wrapLabel
            className="gap-1.5"
            data-support-target="export-my-data"
            onClick={handleExport}
            disabled={exporting}
          >
            <Download className="h-3.5 w-3.5" />
            {exporting ? "Exporting…" : "Export my data"}
          </Button>
          <Button variant="destructive" size="sm" wrapLabel data-support-target="delete-my-account" onClick={() => setOpen(true)}>
            Delete my account
          </Button>
        </div>
      </CardContent>

      <Dialog
        open={open}
        onOpenChange={(next) => {
          setOpen(next);
          if (!next) setConfirmText("");
        }}
      >
        {/* 200% text on a small phone: the question scrolls, and its button wraps. */}
        <DialogContent className="max-h-[100dvh] overflow-y-auto">
          <DialogHeader>
            <DialogTitle>Delete your account?</DialogTitle>
            <DialogDescription>
              {withoutStudio ? WITHOUT_STUDIO : (
                <>
                  You&apos;ll be signed out immediately and won&apos;t be able to log back in. Your
                  profile, body map, consent and intake forms, tattoo records, booking photos and messages are
                  permanently deleted after a 30-day grace period. This cannot be undone.
                </>
              )}{" "}
              Consider{" "}
              <button
                type="button"
                className="underline underline-offset-2 hover:text-foreground"
                onClick={handleExport}
                disabled={exporting}
              >
                exporting a copy of your data
              </button>{" "}
              first.
            </DialogDescription>
          </DialogHeader>

          <div className="space-y-1.5">
            <Label htmlFor="confirm-delete">
              Type <span className="font-semibold">{CONFIRM_WORD}</span> to confirm
            </Label>
            <Input
              id="confirm-delete"
              value={confirmText}
              onChange={(e) => setConfirmText(e.target.value)}
              autoComplete="off"
              disabled={isLoading}
            />
          </div>

          <DialogFooter>
            <Button variant="outline" onClick={() => setOpen(false)} disabled={isLoading}>
              Cancel
            </Button>
            <Button
              variant="destructive"
              wrapLabel
              onClick={handleConfirm}
              disabled={isLoading || confirmText !== CONFIRM_WORD}
            >
              {isLoading ? (
                <>
                  <Loader2 className="mr-2 h-4 w-4 animate-spin" />
                  Deleting…
                </>
              ) : (
                "Delete my account"
              )}
            </Button>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </Card>
  );
}
