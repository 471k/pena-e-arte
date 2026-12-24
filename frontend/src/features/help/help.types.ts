export const HelpRole = {
  Guest:  "guest",
  Client: "client",
  Artist: "artist",
  Owner:  "owner",
  Admin:  "admin",
} as const;
export type HelpRole = typeof HelpRole[keyof typeof HelpRole];

export interface HelpArticle {
  id: string;
  roles: HelpRole[];
  title: string;
  route?: string;
  keywords: string[];
  /** One of the first articles to offer this role, on a page that has none of its own. */
  suggested?: boolean;
  summary: string;
  steps: string[];
  tips?: string[];
  warnings?: string[];
  relatedArticleIds?: string[];
}

export interface FaqItem {
  id: string;
  roles: HelpRole[];
  question: string;
  answer: string;
  relatedArticleIds?: string[];
}

export interface HelpSearchResult {
  type: "article" | "faq";
  id: string;
  score: number;
  matchedOn: "title" | "keyword" | "body" | "question";
}
