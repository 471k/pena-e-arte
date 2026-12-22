import { estimateDeposit, type DepositEstimate, type DepositRuleShape } from "@/features/appointments/depositEstimate";
import type { PublicServiceResponse } from "@/features/services/service.types";

/**
 * What the studio page can say about a service's deposit before an artist is chosen, through the same estimate the
 * booking forms use (C02). A service without a deposit of its own still follows the studio's rule.
 */
export function depositBeforeArtist(
  service: Pick<PublicServiceResponse, "depositAmount" | "durationMinutes">, rule: DepositRuleShape | null,
): DepositEstimate {
  return estimateDeposit({
    packageCovered:  false,
    serviceDeposit:  service.depositAmount,
    rule,
    artistChosen:    false,
    studioAssigns:   false,
    hourlyRate:      null,
    durationMinutes: service.durationMinutes,
  });
}

/** Whether a booking at this studio can come with a deposit: a service has one, or the studio has a rule. */
export function depositCanApply(services: PublicServiceResponse[], rule: DepositRuleShape | null): boolean {
  const withoutService = { depositAmount: null, durationMinutes: 60 };
  return [...services, withoutService].some((s) => depositBeforeArtist(s, rule).kind !== "none");
}
