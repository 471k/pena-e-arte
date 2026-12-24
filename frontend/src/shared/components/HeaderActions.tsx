import type { ReactNode } from "react";
import { useAppSelector } from "@/app/hooks";
import { NotificationBell } from "@/features/notifications/components/NotificationBell";
import { MessagesNavBadge } from "@/features/messaging/components/MessagesNavBadge";
import { openAssistant } from "@/features/support/assistantWindow";
import { AssistantHost, type AssistantTourProps } from "@/features/support/components/AssistantHost";
import { AccountMenuActionsContext } from "./accountMenuActions";

interface HeaderActionsProps {
  /** Owner and artist: opens the layout's feedback dialog. Offered in the help window and the account menu
   *  (OWNER-DASHBOARD 2.6), no longer as a header icon. */
  onFeedback?: () => void;
  /** Owner, artist and client. */
  showMessages?: boolean;
  /** The layout's tour wiring, passed through to AssistantHost. */
  help: AssistantTourProps;
  /** Before the notification bell (the owner's studio-invite bell, which renders only while invites are pending and
   * carries that count). */
  pinned?: ReactNode;
  userMenu: ReactNode;
}

/**
 * The header's right-hand controls: messages, the notification bell and the account menu, side by side at every width.
 * Until 24 Dec 2026 a narrow header folded help and messages into a "More" menu; help has its own button in the corner
 * now (AssistantHost, which also runs the tours), and what is left fits a 320px phone at 200% text.
 */
export function HeaderActions({ onFeedback, showMessages = false, help, pinned, userMenu }: HeaderActionsProps) {
  // While an admin looks at a studio there is no help window (D13), so nothing offers to open it.
  const impersonating: boolean = useAppSelector((s) => Boolean(s.auth.impersonation));

  return (
    // gap-[4px], not gap-1: px spacing so 200% text doesn't double it (see the layouts' header comment).
    <div className="ml-auto flex items-center gap-[4px] sm:gap-3">
      <AssistantHost {...help} onFeedback={onFeedback} />
      {showMessages && <MessagesNavBadge />}
      {pinned}
      <NotificationBell />
      <AccountMenuActionsContext.Provider value={{ openHelp: impersonating ? undefined : () => openAssistant({}), onFeedback }}>
        {userMenu}
      </AccountMenuActionsContext.Provider>
    </div>
  );
}
