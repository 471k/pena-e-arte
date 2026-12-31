import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/shared/components/ui/dialog";
import type { ClientResponse } from "../clientsApi";
import { CreateClientForm } from "./CreateClientForm";

interface NewClientDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The artist already chosen on the page behind it. */
  defaultArtistId?: string;
  onCreated: (client: ClientResponse) => void;
}

/**
 * A new client without leaving the page. Place it BESIDE the page's own form, never inside: React passes an event on
 * through a dialog to the components around it, so saving the client would also submit the form behind it.
 */
export function NewClientDialog({ open, onOpenChange, defaultArtistId, onCreated }: NewClientDialogProps) {
  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent className="max-h-[calc(100dvh-2rem)] w-[calc(100%-2rem)] overflow-y-auto">
        <DialogHeader>
          <DialogTitle>New client</DialogTitle>
          <DialogDescription>
            The booking&apos;s emails go to this address. What you&apos;ve entered for the appointment stays.
          </DialogDescription>
        </DialogHeader>
        <CreateClientForm
          idPrefix="new-client-"
          defaultArtistId={defaultArtistId}
          onCreated={(client) => { onCreated(client); onOpenChange(false); }}
        />
      </DialogContent>
    </Dialog>
  );
}
