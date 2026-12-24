import { useEffect, useMemo, useState, type ReactElement } from "react";
import { useLocation } from "react-router-dom";
import { ChevronRight } from "lucide-react";
import { Alert, AlertDescription } from "@/shared/components/ui/alert";
import { Button } from "@/shared/components/ui/button";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/shared/components/ui/tabs";
import { FaqAccordion } from "@/features/help/components/FaqAccordion";
import { HelpArticleView } from "@/features/help/components/HelpArticleView";
import { HelpLoadError, HelpLoading } from "@/features/help/components/HelpContentStatus";
import { HelpSearchInput } from "@/features/help/components/HelpSearchInput";
import { useLogHelpSearchMutation } from "@/features/help/helpApi";
import { searchHelp } from "@/features/help/helpSearch";
import { HelpRole, type FaqItem, type HelpArticle, type HelpSearchResult } from "@/features/help/help.types";
import { useHelpContent } from "@/features/help/loadHelpContent";
import { Role } from "@/shared/types/roles";
import { suggestArticles, type OpenPage } from "../articlesForPage";
import { noteSearch, showInAssistant, useAssistantWindow } from "../assistantWindow";

const SEARCH_LOG_DEBOUNCE_MS = 800;
const NO_ARTICLES: HelpArticle[] = [];
const NO_FAQS: FaqItem[] = [];

const showArticle = (id: string | null): void => showInAssistant({ articleId: id, query: "" });

interface HelpHomeProps {
  /** One line above everything. */
  notice?: string;
  /** Null for a visitor. */
  role: Role | null;
  goTo: (path: string) => void;
  onFeedback?: () => void;
  onTour?: () => void;
}

/** The articles: search, the ones for this page, then all of them. While the assistant is off it is all the window shows. */
export function HelpHome({ notice, role, goTo, onFeedback, onTour }: HelpHomeProps): ReactElement {
  const { articleId, query } = useAssistantWindow();
  const { pathname, search } = useLocation();
  const [showAllRoles, setShowAllRoles] = useState(false);
  const [logHelpSearch] = useLogHelpSearchMutation();

  // HELP-TEXT-ON-DEMAND: the articles and the FAQ load the first time the window opens.
  const help = useHelpContent(true);
  const allArticles = help.status === "ready" ? help.content.articles : NO_ARTICLES;
  const allFaqs = help.status === "ready" ? help.content.faqs : NO_FAQS;
  const reader: HelpRole = role ?? HelpRole.Guest;
  const readsAll: boolean = role === Role.Admin && showAllRoles;

  const articles = useMemo(
    () => (readsAll ? allArticles : allArticles.filter((a) => a.roles.includes(reader))), [readsAll, reader, allArticles]);
  const faqs = useMemo(() => allFaqs.filter((f) => f.roles.includes(reader)), [reader, allFaqs]);
  const results = useMemo(() => searchHelp(query, articles, faqs), [query, articles, faqs]);
  const article = articles.find((a) => a.id === articleId) ?? null;

  // Debounced, so it never fires on every keystroke: the search itself stays instant, only this side call waits.
  const isSignedIn: boolean = role !== null;
  useEffect(() => {
    // Nothing is logged while the text loads: the count would be 0 for a search that has results. Nor for a visitor.
    if (!isSignedIn || query.trim().length < 2 || help.status !== "ready") return;
    const timer = setTimeout(() => {
      if (!noteSearch(query)) return;
      logHelpSearch({ query: query.trim().toLowerCase(), resultCount: results.length }).unwrap().catch(() => {});
    }, SEARCH_LOG_DEBOUNCE_MS);
    return () => clearTimeout(timer);
  }, [isSignedIn, query, results.length, logHelpSearch, help.status]);

  return (
    <div className="space-y-[16px]">
      {notice && <p className="text-sm text-muted-foreground">{notice}</p>}
      <HelpSearchInput value={query} onChange={(value) => showInAssistant({ query: value })} />

      {help.status === "error" ? (
        <HelpLoadError />
      ) : help.status === "loading" ? (
        <HelpLoading />
      ) : query.length >= 2 ? (
        <SearchResults results={results} query={query} articles={articles} faqs={faqs} />
      ) : article ? (
        <HelpArticleView
          article={article}
          articles={allArticles}
          onBack={() => showArticle(null)}
          onGoToPage={goTo}
          onSelectRelated={showArticle}
        />
      ) : (
        <>
          <Suggestions articles={articles} page={{ pathname, search }} />
          {role === Role.Admin && <AllRolesSwitch checked={showAllRoles} onChange={setShowAllRoles} />}
          <Tabs defaultValue="articles">
            <TabsList className="h-auto min-h-10">
              <TabsTrigger value="articles">All articles</TabsTrigger>
              {faqs.length > 0 && <TabsTrigger value="faq">FAQ</TabsTrigger>}
            </TabsList>
            <TabsContent value="articles"><ArticleList articles={articles} /></TabsContent>
            <TabsContent value="faq"><FaqAccordion items={faqs} /></TabsContent>
          </Tabs>
          {(onTour || onFeedback) && (
            <div className="flex flex-wrap gap-[8px] border-t border-rule pt-[16px]">
              {onTour && <Button type="button" variant="outline" size="sm" className="min-h-10" onClick={onTour}>Take the tour again</Button>}
              {onFeedback && <Button type="button" variant="outline" size="sm" className="min-h-10" onClick={onFeedback}>Send feedback</Button>}
            </div>
          )}
        </>
      )}
    </div>
  );
}

function Suggestions({ articles, page }: { articles: HelpArticle[]; page: OpenPage }): ReactElement | null {
  const { forThisPage, articles: suggested } = suggestArticles(articles, page);
  if (suggested.length === 0) return null;
  return (
    <section aria-labelledby="help-suggestions" className="space-y-[8px]">
      <h3 id="help-suggestions" className="text-sm font-semibold focus:outline-hidden">{forThisPage ? "For this page" : "Good to start with"}</h3>
      <ul className="space-y-[8px]">
        {suggested.map((a) => (
          <li key={a.id}>
            <button
              type="button"
              onClick={() => showArticle(a.id)}
              className="flex min-h-11 w-full items-center justify-between gap-2 rounded-md border border-input px-3 py-2 text-left text-sm transition-colors
                         hover:bg-muted focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
            >
              <span className="min-w-0 break-words">{a.title}</span>
              <ChevronRight className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            </button>
          </li>
        ))}
      </ul>
    </section>
  );
}

const ROW = "flex w-full items-center justify-between gap-2 rounded-md px-3 py-2.5 text-left text-sm transition-colors hover:bg-muted "
  + "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring";

function ArticleList({ articles }: { articles: HelpArticle[] }): ReactElement {
  if (articles.length === 0) return <p className="py-4 text-sm text-muted-foreground">No articles yet.</p>;
  return (
    <ul className="space-y-1">
      {articles.map((a) => (
        <li key={a.id}>
          <button type="button" onClick={() => showArticle(a.id)} className={ROW}>
            <span className="min-w-0 font-medium break-words">{a.title}</span>
            <ChevronRight className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
          </button>
        </li>
      ))}
    </ul>
  );
}

interface SearchResultsProps {
  results: HelpSearchResult[];
  query: string;
  articles: HelpArticle[];
  faqs: FaqItem[];
}

function SearchResults({ results, query, articles, faqs }: SearchResultsProps): ReactElement {
  if (results.length === 0) {
    return (
      <div className="flex flex-col items-center gap-2 py-8 text-center">
        <p className="text-sm text-muted-foreground [overflow-wrap:anywhere]">
          Nothing found for &quot;{query}&quot;. Try a different word, or talk to a person.
        </p>
        <Button variant="outline" size="sm" className="min-h-10" onClick={() => showInAssistant({ query: "" })}>Clear search</Button>
      </div>
    );
  }

  return (
    <div className="space-y-1">
      {results.map((r) => {
        if (r.type === "article") {
          const article = articles.find((a) => a.id === r.id);
          if (!article) return null;
          return (
            <button key={`article-${r.id}`} type="button" onClick={() => showArticle(r.id)} className={ROW}>
              <span className="min-w-0">
                <span className="block font-medium break-words">{article.title}</span>
                <span className="block text-xs text-muted-foreground line-clamp-1">{article.summary}</span>
              </span>
              <ChevronRight className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
            </button>
          );
        }
        const faq = faqs.find((f) => f.id === r.id);
        if (!faq) return null;
        return (
          <div key={`faq-${r.id}`} className="rounded-md px-3 py-2.5 text-sm">
            <p className="font-medium">{faq.question}</p>
            <p className="mt-0.5 text-xs text-muted-foreground">{faq.answer}</p>
          </div>
        );
      })}
    </div>
  );
}

function AllRolesSwitch({ checked, onChange }: { checked: boolean; onChange: (checked: boolean) => void }): ReactElement {
  return (
    <Alert>
      <AlertDescription>
        As a platform admin you can also open every client, artist and owner screen for support. Turn this on to see and search
        their guides too.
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
