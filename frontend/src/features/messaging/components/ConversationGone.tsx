import { useEffect, useRef } from "react";
import { Button } from "@/shared/components/ui/button";

/**
 * In place of a conversation that no longer exists: the client deleted their account, or the studio deleted the client's
 * data. Also for an old link. Not an error to try again.
 */
export function ConversationGone({ onBack }: { onBack: () => void }) {
  const backRef = useRef<HTMLButtonElement>(null);
  // It can take the place of the message box somebody is typing in; the keyboard's place would be lost with the box.
  useEffect(() => {
    if (document.activeElement === document.body) backRef.current?.focus();
  }, []);

  return (
    <div className="flex flex-1 flex-col items-center justify-center gap-3 p-4 text-center">
      <p role="alert" className="text-sm text-muted-foreground">This conversation is no longer available.</p>
      <Button ref={backRef} type="button" variant="outline" className="h-11" onClick={onBack}>Back to all messages</Button>
    </div>
  );
}
