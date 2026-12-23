import { toast } from "sonner";
import type { AppDispatch } from "@/app/store";
import { apiErrorBody, isEmailNotConfirmed } from "@/shared/utils/apiError";
import { authApi } from "./authApi";
import { CONFIRM_EMAIL_COPY as COPY } from "./confirmEmailCopy";

/**
 * For the pages that answer in toasts: when the server refused because the email isn't confirmed, its sentence with
 * "Send the link again". False for every other error, which the caller words itself.
 */
export function toastIfEmailNotConfirmed(dispatch: AppDispatch, error: unknown): boolean {
  if (!isEmailNotConfirmed(error)) return false;

  async function sendAgain() {
    const result = await dispatch(authApi.endpoints.resendVerificationEmail.initiate());
    if (result.error) toast.error(COPY.notSent);
    else toast.success(COPY.sent);
  }
  toast.error(apiErrorBody(error)?.message, { action: { label: COPY.sendAgain, onClick: () => void sendAgain() } });
  return true;
}
