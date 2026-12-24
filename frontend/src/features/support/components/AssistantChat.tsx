import { useEffect, useRef, type FormEvent, type KeyboardEvent, type ReactElement } from "react";
import { useLocation } from "react-router-dom";
import { ArrowUp, ThumbsDown, ThumbsUp, X } from "lucide-react";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { pagePattern } from "@/app/pagePattern";
import { HelpRole } from "@/features/help/help.types";
import { useHelpContent } from "@/features/help/loadHelpContent";
import { SUPPORT_REPLIES } from "@/features/help/supportReplies.generated";
import { Button } from "@/shared/components/ui/button";
import { Textarea } from "@/shared/components/ui/textarea";
import { cn } from "@/shared/utils/cn";
import { suggestQuestions } from "../articlesForPage";
import { ask, askAgain, askWithoutPicture, ownerOf } from "../askAssistant";
import { isAssistantOpen, showInAssistant } from "../assistantWindow";
import type { SupportAnswer } from "../support.types";
import { useRateSupportAnswerMutation } from "../supportApi";
import { chatOf, drafted, pictured, rated, type AskFailure, type Exchange } from "../supportChatSlice";
import { readSupportSession } from "../supportSession";
import { usePictureAdder } from "../usePictureAdder";
import { AddPictureButton, PictureEditorFor, PictureProblem } from "./AddPicture";
import { AnswerBlocks } from "./AnswerBlocks";

const LONGEST_QUESTION = 2_000;
const FAILURE_WORDS: Record<AskFailure, string> = {
  offline: SUPPORT_REPLIES.offline,
  error: SUPPORT_REPLIES.error,
  full: "This chat is full. Start a new one to keep going.",
  picture: "I can't use that picture. Send your question without it, or start over with another one.",
};

const PILL = "inline-flex min-h-[40px] items-center rounded-full border border-input px-[12px] py-[4px] text-left text-sm transition-colors hover:bg-muted "
  + "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring disabled:pointer-events-none disabled:opacity-50";

interface AnswerActions {
  /** Goes to a page of the app; on a phone the window closes first. */
  goTo: (path: string) => void;
  /** Goes to a page and points at one of its controls. */
  showMe: (path: string, target: string | null) => void;
  /** Where a person can be reached: the request, or a page of its own. */
  toPerson: () => void;
}

interface AssistantChatProps extends AnswerActions {
  isSheet: boolean;
  /** `toPerson` stays in the window. */
  staysWithPerson: boolean;
  /** Pictures are switched on. */
  takesPictures: boolean;
  newChat: () => void;
}

/** The conversation, when the assistant is on. */
export function AssistantChat({ isSheet, goTo, showMe, toPerson, staysWithPerson, takesPictures, newChat }: AssistantChatProps): ReactElement {
  const dispatch = useAppDispatch();
  const { pathname, search } = useLocation();
  const role = useAppSelector((s) => s.auth.role);
  const owner: string = useAppSelector(ownerOf);
  const chat = useAppSelector((s) => chatOf(s.supportChat, owner));
  const help = useHelpContent(true);
  const list = useRef<HTMLDivElement>(null);
  const box = useRef<HTMLTextAreaElement>(null);
  const { exchanges, draft, pictureUrl } = chat;
  const adder = usePictureAdder(takesPictures);

  const isWaiting: boolean = exchanges.some((e) => !e.answer && !e.failure);
  const last: Exchange | undefined = exchanges.at(-1);
  const suggestions = exchanges.length === 0 && help.status === "ready"
    ? suggestQuestions(help.content.articles.filter((a) => a.roles.includes(role ?? HelpRole.Guest)), { pathname, search })
    : [];

  // The newest question goes to the top of the list, so a long answer is read from its start. Acceptable useEffect: scrolling.
  useEffect(() => {
    const newest = list.current?.querySelector<HTMLElement>("[data-exchange]:last-of-type");
    if (newest && list.current) list.current.scrollTop = newest.offsetTop - list.current.offsetTop;
  }, [last?.key, last?.answer, last?.failure]);

  /**
   * After a typed "yes" the same happens as after the button under the offer. Only what stays in the window goes by itself
   * to a person: where a visitor's way there is another page, theirs may be a booking that is half filled in.
   */
  function follow(answer: SupportAnswer | null): void {
    if (!answer || !isAssistantOpen()) return;
    if (answer.reply === "showMe" && answer.suggestedRoute) showMe(answer.suggestedRoute, answer.suggestedTarget);
    if (answer.reply === "handoff" && staysWithPerson) toPerson();
  }

  function send(question: string): void {
    const text: string = question.trim();
    if (!text || isWaiting) return;
    // Not on a phone: its keyboard would cover the answer.
    if (!isSheet) box.current?.focus();
    void dispatch(ask(text, pagePattern(pathname))).then(follow);
  }

  function handleSubmit(e: FormEvent): void {
    e.preventDefault();
    send(draft);
  }

  function handleKey(e: KeyboardEvent): void {
    // Enter while a word is being composed (an input method's list) picks the word.
    if (e.key !== "Enter" || e.shiftKey || e.nativeEvent.isComposing) return;
    e.preventDefault();
    send(draft);
  }

  return (
    <div className={cn("flex min-h-0 flex-1 flex-col", adder.isOver && "bg-accent")} {...adder.area}>
      <div ref={list} className="min-h-0 flex-1 overflow-y-auto overscroll-contain px-[16px] py-[16px]">
        {/* A log: what is added is read out, without taking the focus. */}
        <div role="log" aria-label="Chat with the assistant" className="space-y-[16px]">
          <p className="text-sm">{SUPPORT_REPLIES.greeting}</p>
          {exchanges.map((exchange) => (
            <ExchangeView
              key={exchange.key}
              exchange={exchange}
              isLast={exchange === last}
              goTo={goTo}
              showMe={showMe}
              toPerson={toPerson}
              onAgain={() => void dispatch(askAgain(exchange.key)).then(follow)}
              onWithoutPicture={() => void dispatch(askWithoutPicture(exchange.key)).then(follow)}
              onNewChat={newChat}
            />
          ))}
        </div>
        {suggestions.length > 0 && (
          <ul aria-label="Questions to start with" className="mt-[12px] flex flex-wrap gap-[8px]">
            {suggestions.map((article) => (
              <li key={article.id}>
                <button type="button" className={PILL} onClick={() => send(article.title)}>{article.title}</button>
              </li>
            ))}
          </ul>
        )}
      </div>

      <form onSubmit={handleSubmit} className="shrink-0 border-t border-rule px-[12px] pt-[12px] pb-[8px]">
        <p role="status" className="sr-only">{pictureUrl !== null ? "Picture added" : ""}</p>
        {pictureUrl !== null && (
          <div className="mb-[8px] flex items-center gap-[8px]">
            <img src={pictureUrl} alt="The picture that goes with your question" className="h-[64px] max-w-[160px] rounded-md border border-input object-contain" />
            <Button
              type="button" variant="ghost" size="icon" className="size-[40px]" aria-label="Remove the picture" title="Remove the picture"
              onClick={() => { dispatch(pictured({ owner, pictureUrl: null })); box.current?.focus(); }}
            >
              <X className="size-[16px]" aria-hidden="true" />
            </Button>
          </div>
        )}
        <PictureProblem adder={adder} />
        <div className="flex items-end gap-[8px]">
          {takesPictures && <AddPictureButton adder={adder} disabled={pictureUrl !== null} isSmall />}
          <Textarea
            ref={box}
            data-first-focus=""
            aria-label="Ask me anything about the app"
            placeholder="Ask me anything about the app"
            rows={1}
            maxLength={LONGEST_QUESTION}
            value={draft}
            onChange={(e) => dispatch(drafted({ owner, text: e.target.value }))}
            onKeyDown={handleKey}
            className="field-sizing-content max-h-[128px] min-h-[44px] resize-none py-[10px]"
          />
          <Button type="submit" size="icon" aria-label="Send" className="size-[44px] shrink-0" disabled={isWaiting || !draft.trim()}>
            <ArrowUp className="size-[20px]" aria-hidden="true" />
          </Button>
        </div>
        <p className="mt-[6px] text-xs text-muted-foreground">AI can get things wrong. Chats are deleted after 7 days.</p>
      </form>
      <PictureEditorFor adder={adder} onAdd={(url) => dispatch(pictured({ owner, pictureUrl: url }))} />
    </div>
  );
}

interface ExchangeViewProps extends AnswerActions {
  exchange: Exchange;
  isLast: boolean;
  onAgain: () => void;
  onWithoutPicture: () => void;
  onNewChat: () => void;
}

function ExchangeView({ exchange, isLast, goTo, showMe, toPerson, onAgain, onWithoutPicture, onNewChat }: ExchangeViewProps): ReactElement {
  const { question, pictureUrl, answer, failure } = exchange;
  return (
    <div data-exchange="" className="space-y-[12px]">
      <p className="ml-auto w-fit max-w-[85%] rounded-md bg-primary px-[12px] py-[8px] text-sm whitespace-pre-wrap text-primary-foreground [overflow-wrap:anywhere]">
        <span className="sr-only">You: </span>{question}
      </p>
      {/* A fixed height, so nothing moves when it appears. */}
      {pictureUrl !== null && <img src={pictureUrl} alt="The picture you sent" className="ml-auto h-[128px] max-w-[85%] rounded-md border border-input object-contain" />}
      {answer ? (
        <AnswerView exchange={exchange} answer={answer} goTo={goTo} showMe={showMe} toPerson={toPerson} />
      ) : failure ? (
        <div className="space-y-[8px]">
          <p className="text-sm">{FAILURE_WORDS[failure]}</p>
          {isLast && (failure === "full" ? (
            <button type="button" className={PILL} onClick={onNewChat}>Start a new chat</button>
          ) : failure === "picture" ? (
            <button type="button" className={PILL} onClick={onWithoutPicture}>Send it without the picture</button>
          ) : (
            <div className="flex flex-wrap gap-[8px]">
              <button type="button" className={PILL} onClick={onAgain}>Try again</button>
              {failure === "error" && <button type="button" className={PILL} onClick={toPerson}>Send it to a person</button>}
            </div>
          ))}
        </div>
      ) : (
        <p className="text-sm text-muted-foreground motion-safe:animate-pulse">Looking that up…</p>
      )}
    </div>
  );
}

function AnswerView({ exchange, answer, goTo, showMe, toPerson }: AnswerActions & { exchange: Exchange; answer: SupportAnswer }): ReactElement {
  const route: string | null = answer.suggestedRoute !== null && pagePattern(answer.suggestedRoute) !== null ? answer.suggestedRoute : null;
  const hasButtons: boolean = route !== null || answer.handoff || answer.outcome === "answered";
  return (
    <div className="space-y-[8px]">
      <AnswerBlocks blocks={answer.blocks} onOpenPage={goTo} />
      {answer.sources.length > 0 && (
        <p className="text-xs text-muted-foreground">
          From:{" "}
          {answer.sources.map((source, i) => (
            <span key={source.articleId}>
              {i > 0 && ", "}
              <button
                type="button"
                className="rounded-sm text-left text-link underline underline-offset-2 hover:no-underline focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                onClick={() => showInAssistant({ view: "articles", articleId: source.articleId, query: "" })}
              >
                {source.title}
              </button>
            </span>
          ))}
        </p>
      )}
      {hasButtons && (
        <div className="flex flex-wrap items-center gap-[8px]">
          {route !== null && (
            <button type="button" className={cn(PILL, "font-medium text-link")} onClick={() => showMe(route, answer.suggestedTarget)}>Show me</button>
          )}
          {answer.handoff && (
            <button type="button" className={cn(PILL, "font-medium text-link")} onClick={toPerson}>Send it to a person</button>
          )}
          {answer.outcome === "answered" && <Thumbs exchange={exchange} answerId={answer.id} />}
        </div>
      )}
    </div>
  );
}

function Thumbs({ exchange, answerId }: { exchange: Exchange; answerId: string }): ReactElement {
  const dispatch = useAppDispatch();
  const guest: boolean = useAppSelector((s) => s.auth.role === null);
  const [rate] = useRateSupportAnswerMutation();

  function vote(helpful: boolean): void {
    if (exchange.helpful === helpful) return;
    const before: boolean | null = exchange.helpful;
    dispatch(rated({ key: exchange.key, helpful }));
    rate({ guest, sessionToken: guest ? readSupportSession() : null, messageId: answerId, helpful })
      .unwrap()
      .catch(() => dispatch(rated({ key: exchange.key, helpful: before })));
  }

  return (
    <>
      {([[true, "Helpful", ThumbsUp], [false, "Not helpful", ThumbsDown]] as const).map(([helpful, name, Icon]) => (
        <button
          key={name}
          type="button"
          aria-label={name}
          title={name}
          aria-pressed={exchange.helpful === helpful}
          onClick={() => vote(helpful)}
          className={cn(PILL, "size-[40px] justify-center p-0", exchange.helpful === helpful && "bg-primary text-primary-foreground hover:bg-primary/90")}
        >
          <Icon className="size-[16px]" aria-hidden="true" />
        </button>
      ))}
    </>
  );
}
