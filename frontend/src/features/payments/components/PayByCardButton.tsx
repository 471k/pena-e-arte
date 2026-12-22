import { CreditCard } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { PAY_BY_CARD_LABEL, POK_CARD_FORM_NOTICE } from "@/features/payments/pokCardFormNotice";

/**
 * RUN16 (5.10): what a page shows in place of POK's card form until the person asks for it: the checkouts' "Pay by
 * card" and, with its own `label`, the saved-cards page's "Add a card". The line above it never changes. The caller keeps the
 * "opened" state, not this component, so a failed attempt's "Try again" brings the form straight back instead of
 * asking for the click a second time: once opened, the checkout behaves exactly as before.
 */
export function PayByCardButton({ onOpen, label = PAY_BY_CARD_LABEL }: { onOpen: () => void; label?: string }) {
  return (
    <div className="space-y-3" data-testid="pay-by-card">
      <p className="text-sm text-muted-foreground">{POK_CARD_FORM_NOTICE}</p>
      <Button type="button" className="w-full" onClick={onOpen}>
        <CreditCard aria-hidden="true" className="h-4 w-4 mr-2" />
        {label}
      </Button>
    </div>
  );
}
