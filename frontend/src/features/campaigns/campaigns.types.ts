export type CampaignAudience = "AllClients" | "ClientsWithNoRecentVisit" | "Custom";
export type CampaignStatus = "Draft" | "Sending" | "Sent" | "Failed";

export interface CampaignResponse {
  id: string;
  subject: string;
  bodyHtml: string;
  audience: CampaignAudience;
  status: CampaignStatus;
  noRecentVisitDays: number | null;
  customClientIds: string[];
  sentAt: string | null;
  recipientCount: number;
  deliveredCount: number;
  createdAt: string;
  /** CMP1: why a Failed campaign was not sent (the plan's monthly allowance was too small). */
  failureReason?: string | null;
  /** CMP3: emails whose outcome is unknown (the run stopped between claiming and sending them); never re-sent. */
  unknownCount?: number;
}

/** GET campaigns/usage (CMP1): campaign emails this calendar month (UTC) against the plan's allowance.
 *  CMP3: always a number; a plan without a cap allows 0 (there is no "unlimited"). */
export interface CampaignEmailUsageResponse {
  limit: number;
  used: number;
  remaining: number;
}

export interface CreateCampaignRequest {
  subject: string;
  bodyHtml: string;
  audience: CampaignAudience;
  noRecentVisitDays?: number;
  customClientIds?: string[];
}
