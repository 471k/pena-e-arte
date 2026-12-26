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
/** How it was sent: the form alone, from a chat with the assistant, or by a visitor. */
export type SupportSource = "Form" | "Assistant" | "Guest";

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
  /** Pictures they ticked, already uploaded. */
  screenshotIds?:   string[];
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
  /** Pictures that came with it and are deleted by now. */
  removedPictureCount?: number;
  routedTo?:       SupportReader;
  /** Someone answered since they last opened it. */
  hasNewAnswer?:   boolean;
  /** When a TattooOS admin read the chat it came from. */
  chatReadAt?:     string[];
}

/** A report as the platform admin sees it (platform/feedback): adds the internal note, and a visitor's email address. */
export interface FeedbackReportResponse extends MyFeedbackReportResponse {
  adminNote:        string | null;
  guestEmail:       string | null;
  category:         SupportCategory;
  source:           SupportSource;
  routedTo:         SupportReader;
  aboutStudioOwner: boolean;
  /** The admin who takes care of it. */
  assignedToUserId: string | null;
  /** The chat it came from is still there (seven days). */
  hasChat:          boolean;
  chatReadAt:       string[];
}

/** The inbox's filters (GET platform/feedback). */
export interface FeedbackReportFilters {
  type?:     string;
  status?:   string;
  source?:   SupportSource;
  reader?:   SupportReader;
  /** An admin's id, or "none". */
  assignee?: string;
}

export interface PlatformAdmin {
  id:   string;
  name: string;
}

/** What the chat behind a request looked like, without a word of it. */
export interface SupportChatFigures {
  startedAt: string;
  deletedAt: string;
  answers: {
    askedAt:      string;
    outcome:      string;
    articles:     string[];
    inputTokens:  number;
    outputTokens: number;
    latencyMs:    number;
    helpful:      boolean | null;
  }[];
}

export interface SupportChatText {
  /** The picture itself isn't there: a person only gets one that was sent with the request. */
  lines: { at: string; fromPerson: boolean; text: string; hasPicture: boolean }[];
}

/** A request as the studio's owner sees it (support/studio-requests). */
export interface StudioSupportRequest extends MyFeedbackReportResponse {
  /** From the studio's own client or artist record; null when there is none any more. */
  submitterName: string | null;
  clientId:      string | null;
  category:      SupportCategory;
}

export interface StudioSupportRequestPage {
  items:      StudioSupportRequest[];
  totalCount: number;
  page:       number;
  pageSize:   number;
}

export interface StudioSupportRequestFilters {
  status?:   string;
  from?:     string;
  to?:       string;
  page?:     number;
  pageSize?: number;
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
