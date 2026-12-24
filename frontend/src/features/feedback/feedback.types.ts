export const FEEDBACK_TYPE = {
  BugReport:      "BugReport",
  FeatureRequest: "FeatureRequest",
  General:        "General",
  SupportRequest: "SupportRequest",
} as const;
export type FeedbackType = (typeof FEEDBACK_TYPE)[keyof typeof FEEDBACK_TYPE];

/** What a support request is called in the emails about it, e.g. "SR-1A2B3C4D" (SupportReference on the server). */
export function supportReference(id: string): string {
  return `SR-${id.replaceAll("-", "").slice(0, 8).toUpperCase()}`;
}

export const FEEDBACK_STATUS = {
  Open:      "Open",
  Reviewing: "Reviewing",
  Resolved:  "Resolved",
  Dismissed: "Dismissed",
} as const;
export type FeedbackStatus = (typeof FEEDBACK_STATUS)[keyof typeof FEEDBACK_STATUS];

/** Who reads a support request: the TattooOS team, or the studio's owner. */
export type SupportReader = "PlatformAdmin" | "StudioOwner";
export type SupportCategory = "Studio" | "Platform" | "Account" | "Other";

export interface SendSupportRequest {
  text:             string;
  category:         SupportCategory;
  /** Who they picked. The server decides, and says who got it. */
  reader:           SupportReader;
  aboutStudioOwner: boolean;
  /** Only from someone who is in no studio right now: which of theirs they mean. */
  studioId:         string | null;
  /** The chat it comes from. */
  conversationId:   string | null;
}

export interface SupportRequestSent {
  id:        string;
  reference: string;
  routedTo:  SupportReader;
}

/** A report as its submitter sees it (GET feedback/mine, POST feedback). No adminNote: the API
 *  doesn't send the admin's internal note to the submitter at all. */
export interface MyFeedbackReportResponse {
  id:              string;
  type:            FeedbackType;
  title:           string;
  body:            string;
  status:          FeedbackStatus;
  studioName:      string;
  submitterRole:   string;
  createdAt:       string;
  resolvedAt:      string | null;
  attachmentUrls?: string[];
  routedTo?:       SupportReader;
  /** Someone answered since they last opened it. */
  hasNewAnswer?:   boolean;
}

/** A report as the platform admin sees it (platform/feedback): adds the internal note. */
export interface FeedbackReportResponse extends MyFeedbackReportResponse {
  adminNote: string | null;
}

export interface SubmitFeedbackRequest {
  type:            FeedbackType;
  title:           string;
  body:            string;
  attachmentUrls?: string[];
}

export interface UpdateFeedbackStatusRequest {
  status:     FeedbackStatus;
  adminNote: string | null;
}

export interface FeedbackMessageResponse {
  id:               string;
  feedbackReportId: string;
  authorUserId:     string;
  authorRole:       string;
  body:             string;
  createdAt:        string;
}

export interface PostFeedbackMessageRequest {
  body: string;
}
