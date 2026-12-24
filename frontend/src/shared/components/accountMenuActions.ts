import { createContext, useContext } from "react";

/**
 * What the header can do for the account menu (OWNER-DASHBOARD 2.8): open the help window, and send feedback where the
 * layout offers it. HeaderActions provides it around the menu it is given, so the layouts pass the menu unchanged.
 * Outside a header (a test, a page that renders the menu alone) both are absent and their items are left out.
 */
export interface AccountMenuActions {
  openHelp?: () => void;
  onFeedback?: () => void;
}

export const AccountMenuActionsContext = createContext<AccountMenuActions>({});

export function useAccountMenuActions(): AccountMenuActions {
  return useContext(AccountMenuActionsContext);
}
