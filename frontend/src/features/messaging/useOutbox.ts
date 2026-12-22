import { useCallback, useEffect, useRef, useState } from "react";
import { toast } from "sonner";
import { useSendMessageMutation } from "./messagingApi";

export interface OutgoingMessage {
  key:  number;
  body: string;
  /** When it was written, for the day line above it. */
  at:   string;
}

/**
 * Messages on their way (MESSAGES-PAGE step 2, C4). The box is free again at once; what was in it waits here and is sent
 * one at a time, so two quick messages arrive in the order they were written. When one fails, it and everything written
 * after it go back into the box, in order: sending the later ones alone would change what was said.
 */
export function useOutbox({ conversationId, name, giveBack }: {
  conversationId: string;
  name: string;
  /** Puts unsent text in front of what is in the box now. */
  giveBack: (text: string) => void;
}) {
  const [sendMessage] = useSendMessageMutation();
  const [outgoing, setOutgoing] = useState<OutgoingMessage[]>([]);
  const waiting = useRef<OutgoingMessage[]>([]);
  const sending = useRef(false);
  const lastKey = useRef(0);
  const open    = useRef(true);
  useEffect(() => {
    open.current = true;
    return () => { open.current = false; };
  }, []);

  const send = useCallback(async (body: string) => {
    lastKey.current += 1;
    waiting.current = [...waiting.current, { key: lastKey.current, body, at: new Date().toISOString() }];
    setOutgoing(waiting.current);
    if (sending.current) return;
    sending.current = true;
    while (waiting.current.length > 0) {
      const result = await sendMessage({ conversationId, body: waiting.current[0].body });
      if ("error" in result) {
        const unsent = waiting.current;
        waiting.current = [];
        const [one, many] = [`Your message to ${name} wasn't sent.`, `Your last ${unsent.length} messages to ${name} weren't sent.`];
        // The person may have opened another conversation meanwhile; then there is no box to put the text back in.
        if (open.current) giveBack(unsent.map((m) => m.body).join("\n"));
        const where = unsent.length === 1 ? " It's back in the box." : " They're back in the box.";
        toast.error((unsent.length === 1 ? one : many) + (open.current ? where : ""));
      } else {
        waiting.current = waiting.current.slice(1);
      }
      setOutgoing(waiting.current);
    }
    sending.current = false;
  }, [conversationId, name, giveBack, sendMessage]);

  return { outgoing, send };
}
