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
}

/** GET campaigns/usage (CMP1): campaign emails this calendar month (UTC) against the plan's allowance.
 *  `limit` null = no monthly limit, and then `remaining` is null too. */
export interface CampaignEmailUsageResponse {
  limit: number | null;
  used: number;
  remaining: number | null;
}

export interface CreateCampaignRequest {
  subject: string;
  bodyHtml: string;
  audience: CampaignAudience;
  noRecentVisitDays?: number;
  customClientIds?: string[];
}
