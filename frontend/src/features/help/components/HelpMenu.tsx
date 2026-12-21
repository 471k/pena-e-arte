import { useEffect, useMemo, useRef, useState } from "react";
import { useNavigate } from "react-router-dom";
import { HelpCircle, ChevronRight, MessageSquareMore } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import {
  Sheet, SheetContent, SheetHeader, SheetTitle,
} from "@/shared/components/ui/sheet";
import { Tabs, TabsList, TabsTrigger, TabsContent } from "@/shared/components/ui/tabs";
import { Alert, AlertDescription } from "@/shared/components/ui/alert";
import { useAppSelector } from "@/app/hooks";
import { useHelpContent } from "../loadHelpContent";
import { searchHelp } from "../helpSearch";
import { OPEN_HELP_ARTICLE_EVENT, OPEN_HELP_SEARCH_EVENT } from "../openHelpArticle";
import { useLogHelpSearchMutation } from "../helpApi";
import { useOnboardingTour } from "../useOnboardingTour";
import { HelpSearchInput } from "./HelpSearchInput";
import { HelpArticleView } from "./HelpArticleView";
import { FaqAccordion } from "./FaqAccordion";
import { ContactSupportPanel } from "./ContactSupportPanel";
import { HelpLoadError, HelpLoading } from "./HelpContentStatus";
import type { HelpArticle, FaqItem, HelpRole, HelpSearchResult } from "../help.types";
import type { Role } from "@/shared/types/roles";
import type { TourStep } from "@/shared/components/OnboardingTour";
import type { OwnerTourFacts } from "../tours/ownerTour";

const SEARCH_LOG_DEBOUNCE_MS = 800;
const NO_ARTICLES: HelpArticle[] = [];
const NO_FAQS: FaqItem[] = [];

/** The layout's tour wiring, which HeaderActions passes through unchanged. */
export interface HelpMenuTourProps {
  onBeforeTourStep?: (step: TourStep) => void;
  /** Called when the tour is completed or skipped (the layout makes its nav drawer modal again). */
  onTourEnd?: () => void;
  /** Client only: include the tour's "Payment Methods" step (shown only while saved cards are on, C-9). */
  showPaymentMethodsTourStep?: boolean;
  /** Owner only: whether each conditional owner step's target will render, `undefined` while still loading.
   * The owner tour waits for it and leaves out the steps whose targets won't render. */
  ownerTourFacts?: OwnerTourFacts;
}

interface HelpMenuProps extends HelpMenuTourProps {
  /** Controlled open state, for a header that opens Help from its "More" menu. Uncontrolled when omitted. */
  open?: boolean;
  onOpenChange?: (open: boolean) => void;
  /** False when the header is folded: Help is then opened from "More", and this stays mounted for its sheet and
   * the tours. */
  showTrigger?: boolean;
  /** The header's fold (useHeaderFold): the tour's Help step points at "More" instead of the hidden button. */
  headerFolded?: boolean;
  /** Owner and artist: "Send feedback", the panel's last item (OWNER-DASHBOARD 2.6; it was a header icon). */
  onFeedback?: () => void;
}

export function HelpMenu({
  onBeforeTourStep, onTourEnd, showPaymentMethodsTourStep = false, ownerTourFacts,
  open: controlledOpen, onOpenChange, showTrigger = true, headerFolded = false, onFeedback,
}: HelpMenuProps) {
  const [uncontrolledOpen, setUncontrolledOpen] = useState(false);
  const open = controlledOpen ?? uncontrolledOpen;
  const setOpen = (next: boolean) => (onOpenChange ? onOpenChange(next) : setUncontrolledOpen(next));
  const [query, setQuery] = useState("");
  const [selectedArticleId, setSelectedArticleId] = useState<string | null>(null);
  const [showAllRoles, setShowAllRoles] = useState(false);
  const role = useAppSelector((s) => s.auth.role) as HelpRole | null;
  const navigate = useNavigate();
  const [logHelpSearch] = useLogHelpSearchMutation();
  const loggedQueriesRef = useRef<Set<string>>(new Set());
  const { tourElement, restartTour } = useOnboardingTour(
    role as Role | null, onBeforeTourStep, onTourEnd, showPaymentMethodsTourStep, ownerTourFacts, headerFolded,
  );

  // HELP-TEXT-ON-DEMAND: the articles and FAQ load the first time Help opens (this menu stays mounted for the tours).
  const help = useHelpContent(open);
  const allArticles = help.status === "ready" ? help.content.articles : NO_ARTICLES;
  const allFaqs = help.status === "ready" ? help.content.faqs : NO_FAQS;

  const scopedArticles = useMemo(() => {
    if (!role) return [];
    if (role === "admin" && showAllRoles) return allArticles;
    return allArticles.filter((a) => a.roles.includes(role));
  }, [role, showAllRoles, allArticles]);

  const scopedFaqs = useMemo(() => {
    if (!role) return [];
    return allFaqs.filter((f) => f.roles.includes(role));
  }, [role, allFaqs]);

  const results = useMemo(
    () => searchHelp(query, scopedArticles, scopedFaqs),
    [query, scopedArticles, scopedFaqs],
  );

  const selectedArticle = scopedArticles.find((a) => a.id === selectedArticleId) ?? null;

  function handleGoToPage(route: string) {
    setOpen(false);
    navigate(route);
  }

  function handleClose(next: boolean) {
    setOpen(next);
    if (!next) {
      setQuery("");
      setSelectedArticleId(null);
      loggedQueriesRef.current.clear();
    }
  }

  // Debounce the search-analytics log call so it never fires on every keystroke —
  // the visible search above stays instant, only this side-channel call is delayed.
  useEffect(() => {
    // Nothing is logged while the text loads: the count would be 0 for a search that has results.
    if (query.trim().length < 2 || help.status !== "ready") return;
    const timer = setTimeout(() => {
      const normalized = query.trim().toLowerCase();
      if (loggedQueriesRef.current.has(normalized)) return;
      loggedQueriesRef.current.add(normalized);
      logHelpSearch({ query: normalized, resultCount: results.length })
        .unwrap()
        .catch(() => {});
    }, SEARCH_LOG_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [query, results.length, logHelpSearch, help.status]);

  useEffect(() => {
    function handler(e: KeyboardEvent) {
      const target = e.target as HTMLElement;
      const isTyping = ["INPUT", "TEXTAREA"].includes(target.tagName);
      if (e.key === "?" && e.shiftKey && !isTyping) {
        e.preventDefault();
        setOpen(true);
      }
    }
    // The quick search opens Help at an article (openHelpArticle). An article outside this role's guides
    // simply shows the Help home, as an unknown id always has.
    function onOpenArticle(e: Event) {
      setQuery("");
      setSelectedArticleId((e as CustomEvent<string>).detail);
      setOpen(true);
    }
    // The quick search's "See all N help articles" row: Help opens on its own search for the same text.
    function onOpenSearch(e: Event) {
      const text = (e as CustomEvent<string>).detail;
      // That text was typed into the staff search, where most of what is typed is a client's name, an email or
      // a phone number. It is searched here but never sent to the Help search log: only what a person types
      // into Help itself is recorded there.
      loggedQueriesRef.current.add(text.trim().toLowerCase());
      setSelectedArticleId(null);
      setQuery(text);
      setOpen(true);
    }
    window.addEventListener("keydown", handler);
    window.addEventListener(OPEN_HELP_ARTICLE_EVENT, onOpenArticle);
    window.addEventListener(OPEN_HELP_SEARCH_EVENT, onOpenSearch);
    return () => {
      window.removeEventListener("keydown", handler);
      window.removeEventListener(OPEN_HELP_ARTICLE_EVENT, onOpenArticle);
      window.removeEventListener(OPEN_HELP_SEARCH_EVENT, onOpenSearch);
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- setOpen only switches between two stable setters
  }, []);

  return (
    <>
      {showTrigger && (
        <Button
          variant="ghost" size="icon" className="h-8 w-8"
          onClick={() => setOpen(true)}
          title="Help" aria-label="Open help menu"
          data-tour={role ? `${role}-help-button` : undefined}
        >
          <HelpCircle className="h-4 w-4" />
        </Button>
      )}

      {tourElement}

      <Sheet open={open} onOpenChange={handleClose}>
        <SheetContent side="right" className="w-full sm:max-w-md flex flex-col">
          <SheetHeader>
            <SheetTitle>Help</SheetTitle>
          </SheetHeader>

          <HelpSearchInput value={query} onChange={setQuery} autoFocus />

          {help.status === "error" ? (
            <HelpLoadError />
          ) : help.status === "loading" ? (
            <HelpLoading />
          ) : query.length >= 2 ? (
            <SearchResultsList
              results={results}
              query={query}
              articles={scopedArticles}
              faqs={scopedFaqs}
              onSelectArticle={(id) => { setSelectedArticleId(id); setQuery(""); }}
              onClearQuery={() => setQuery("")}
            />
          ) : selectedArticle ? (
            <HelpArticleView
              article={selectedArticle}
              articles={allArticles}
              onBack={() => setSelectedArticleId(null)}
              onGoToPage={handleGoToPage}
              onSelectRelated={setSelectedArticleId}
            />
          ) : (
            <Tabs defaultValue="guides" className="flex-1 flex flex-col overflow-hidden">
              <TabsList>
                <TabsTrigger value="guides">Guides</TabsTrigger>
                <TabsTrigger value="faq">FAQ</TabsTrigger>
                <TabsTrigger value="support">Contact Support</TabsTrigger>
              </TabsList>
              <TabsContent value="guides" className="flex-1 overflow-y-auto space-y-3">
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => { setOpen(false); restartTour(); }}
                >
                  Take the tour again
                </Button>
                {role === "admin" && (
                  <AdminAllRolesToggle checked={showAllRoles} onChange={setShowAllRoles} />
                )}
                <GuideList articles={scopedArticles} onSelect={setSelectedArticleId} />
              </TabsContent>
              <TabsContent value="faq" className="flex-1 overflow-y-auto">
                <FaqAccordion items={scopedFaqs} />
              </TabsContent>
              <TabsContent value="support" className="flex-1 overflow-y-auto">
                <ContactSupportPanel />
              </TabsContent>
            </Tabs>
          )}
          {onFeedback && (
            <div className="border-t pt-3">
              <Button
                type="button" variant="outline" className="min-h-10 w-full gap-2"
                onClick={() => { setOpen(false); onFeedback(); }}
              >
                <MessageSquareMore className="h-4 w-4" aria-hidden="true" />
                Send feedback
              </Button>
            </div>
          )}
        </SheetContent>
      </Sheet>
    </>
  );
}

interface SearchResultsListProps {
  results: HelpSearchResult[];
  query: string;
  articles: HelpArticle[];
  faqs: FaqItem[];
  onSelectArticle: (id: string) => void;
  onClearQuery: () => void;
}

function SearchResultsList({ results, query, articles, faqs, onSelectArticle, onClearQuery }: SearchResultsListProps) {
  if (results.length === 0) {
    return (
      <div className="flex-1 flex flex-col items-center justify-center gap-2 py-8 text-center">
        <p className="text-sm text-muted-foreground">
          No results for &quot;{query}&quot;. Try a different word, or browse Guides and FAQ below.
        </p>
        <Button variant="outline" size="sm" onClick={onClearQuery}>Clear search</Button>
      </div>
    );
  }

  return (
    <div className="flex-1 overflow-y-auto space-y-1 pt-2">
      {results.map((r) => {
        if (r.type === "article") {
          const article = articles.find((a) => a.id === r.id);
          if (!article) return null;
          return (
            <button
              key={`article-${r.id}`}
              type="button"
              onClick={() => onSelectArticle(r.id)}
              className="w-full flex items-center justify-between gap-2 rounded-md px-3 py-2.5 text-left text-sm hover:bg-muted transition-colors"
            >
              <div>
                <p className="font-medium">{article.title}</p>
                <p className="text-xs text-muted-foreground line-clamp-1">{article.summary}</p>
              </div>
              <ChevronRight className="h-4 w-4 shrink-0 text-muted-foreground" />
            </button>
          );
        }
        const faq = faqs.find((f) => f.id === r.id);
        if (!faq) return null;
        return (
          <div key={`faq-${r.id}`} className="rounded-md px-3 py-2.5 text-sm">
            <p className="font-medium">{faq.question}</p>
            <p className="text-xs text-muted-foreground mt-0.5">{faq.answer}</p>
          </div>
        );
      })}
    </div>
  );
}

function GuideList({ articles, onSelect }: { articles: HelpArticle[]; onSelect: (id: string) => void }) {
  if (articles.length === 0) {
    return <p className="text-sm text-muted-foreground py-4">No guides available yet.</p>;
  }

  return (
    <div className="space-y-1">
      {articles.map((article) => (
        <button
          key={article.id}
          type="button"
          onClick={() => onSelect(article.id)}
          className="w-full flex items-center justify-between gap-2 rounded-md px-3 py-2.5 text-left text-sm hover:bg-muted transition-colors"
        >
          <span className="font-medium">{article.title}</span>
          <ChevronRight className="h-4 w-4 shrink-0 text-muted-foreground" />
        </button>
      ))}
    </div>
  );
}

function AdminAllRolesToggle({ checked, onChange }: { checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <Alert>
      <AlertDescription className="flex items-center justify-between gap-3">
        <span>
          As a platform admin you can also open every Client, Artist, and Owner screen for
          support purposes. Toggle below to search their guides too.
        </span>
      </AlertDescription>
      <Button
        type="button"
        variant={checked ? "default" : "outline"}
        size="sm"
        className="col-start-2 mt-2"
        onClick={() => onChange(!checked)}
      >
        {checked ? "Showing all roles' guides" : "Show all roles' guides"}
      </Button>
    </Alert>
  );
}
