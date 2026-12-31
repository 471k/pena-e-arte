import { useState, useMemo } from "react";
import { useParams, Link, useNavigate, useLocation } from "react-router-dom";
import { toast } from "sonner";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import {
  ArrowLeft,
  Banknote,
  Building2,
  Clock,
  ExternalLink,
  Eye,
  Loader2,
  PauseCircle,
  PlayCircle,
  Ticket,
  XCircle,
} from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  useGetStudioByIdQuery,
  useSuspendStudioMutation,
  useUnsuspendStudioMutation,
  type StudioResponse,
} from "@/features/studios/studiosApi";
import {
  useGetPlatformSubscriptionsQuery,
  useGetAdminStudioSummaryQuery,
  useGetPlatformReferralCodesQuery,
  useGenerateReferralCodeForStudioMutation,
  useStartImpersonationMutation,
} from "@/features/platform/platformApi";
import { useGetAdminPlansQuery } from "@/features/billing/billingApi";
import type { PlatformSubscriptionResponse } from "@/features/platform/platform.types";
import { useAppDispatch } from "@/app/hooks";
import { startImpersonation as beginImpersonationSession } from "@/features/auth/authSlice";
import { SUPPORT_VIEW_HOME } from "@/shared/hooks/useSupportView";
import { ReferralCodeRow } from "./PlatformReferralPage";
import { ActivationReceiptNotice, CashActivationForm, type ActivationReceipt } from "./CashActivationForm";
import { ActionReceiptNotice } from "./ActionReceipt";
import { OwnerTwoStep } from "./OwnerTwoStep";
import { AUDIT_ACTIONS, receiptFromState, suspendedSummary, useActionReceipt } from "./receipts";
import { extractErrorMessage } from "@/shared/utils/extractErrorMessage";
import { CancelSubscriptionReview } from "./CancelSubscriptionReview";
import { ExtendTrialReview } from "./ExtendTrialReview";
import { RecentRefundsList } from "./RefundInvestigation";
import { TRIAL_EXTENDABLE, knowSubscriptionStatus, paymentAction, planOf } from "./subscriptionKnowledge";
import { describeLoadError } from "./describeLoadError";
import { unpaidCashLine } from "./unpaidCashLine";
import { formatTiraneDay } from "@/features/platform/invoicesToIssue";

/** What the owner chose, and why Discover may still not show the studio. The server decides whether it does. */
function discoverListingText(studio: StudioResponse): string {
  if (studio.listedOnDiscover === false) return "Off (direct link only)";
  if (studio.isOnDiscover !== false) return "Listed";
  return studio.isActive && studio.isPublished
    ? "On, but not shown: no artist with a page yet"
    : "On, but not shown: the page is closed";
}

const STATUS_CLASSES: Record<string, string> = {
  Active:         "bg-green-100 text-green-800 dark:bg-green-900/30 dark:text-green-300",
  Trialing:       "bg-blue-100 text-blue-700 dark:bg-blue-900/30 dark:text-blue-300",
  PastDue:        "bg-yellow-100 text-yellow-800 dark:bg-yellow-900/30 dark:text-yellow-300",
  GracePeriod:    "bg-orange-100 text-orange-700 dark:bg-orange-900/30 dark:text-orange-300",
  Cancelled:      "bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-300",
  NoSubscription: "bg-muted text-muted-foreground",
  Suspended:      "bg-amber-100 text-amber-800 dark:bg-amber-900/30 dark:text-amber-300",
  Unknown:        "border border-dashed text-muted-foreground",
};

const STATUS_LABELS: Record<string, string> = {
  Active:         "Active",
  Trialing:       "In Trial",
  PastDue:        "Past Due",
  GracePeriod:    "Grace Period",
  Cancelled:      "Cancelled",
  NoSubscription: "No Subscription",
  Suspended:      "Suspended",
  Unknown:        "Subscription unknown",
};
const CANCELLABLE      = new Set(["Active", "PastDue", "Trialing", "GracePeriod"]);

/** When something happened, in the reader's zone. A plan's days are Tirana's instead: formatTiraneDay. */
function fmt(date: string | Date) {
  return new Date(date).toLocaleDateString("en-GB", {
    day: "numeric", month: "short", year: "numeric",
  });
}

export function AdminStudioDetailPage() {
  const { studioId } = useParams<{ studioId: string }>();
  const navigate = useNavigate();
  const dispatch = useAppDispatch();

  useDocumentMeta({ title: "Studio Details — Platform Admin", canonical: `/platform/studios/${studioId ?? ""}` });

  const { data: studio, isLoading: studioLoading, isError, error: studioError, refetch: refetchStudio } =
    useGetStudioByIdQuery(studioId!, { skip: !studioId });
  // One studio's subscription and referral codes, not the whole platform's (D08). The list's own query
  // arrives in router state, so Back returns to the same filters and page with this studio in focus.
  const location   = useLocation();
  const listSearch = (location.state as { listSearch?: string } | null)?.listSearch;
  const backTo     = `/platform/studios${listSearch ?? `?focus=${studioId ?? ""}`}`;
  const subsQuery = useGetPlatformSubscriptionsQuery(
    { studioId: studioId! }, { skip: !studioId, refetchOnMountOrArgChange: true });
  const subscriptions = subsQuery.data;
  const { data: plans = [] } = useGetAdminPlansQuery();
  const { data: summary, isLoading: summaryLoading } =
    useGetAdminStudioSummaryQuery(studioId!, { skip: !studioId });
  const { data: scopedReferralCodes, isLoading: codesLoading } =
    useGetPlatformReferralCodesQuery({ studioId: studioId! }, { skip: !studioId });
  const studioReferralCodes = scopedReferralCodes ?? [];

  const sub: PlatformSubscriptionResponse | undefined = useMemo(
    () => subscriptions?.find((s) => s.studioId === studioId),
    [subscriptions, studioId],
  );

  // D02: the subscription is known, still loading, or failed. Only "known" is a status; the other two are
  // never "No subscription", and every action that depends on the status waits for it.
  const subKnowledge = knowSubscriptionStatus(subsQuery, sub && planOf(sub));
  const isSuspended = studio ? !studio.isActive : false;
  const subStatus   = subKnowledge.kind === "known" ? subKnowledge.status : "Unknown";
  const badgeStatus = isSuspended ? "Suspended" : subStatus;

  // Platform actions
  const [confirmPlatform, setConfirmPlatform] = useState<"suspend" | "unsuspend" | null>(null);
  const [suspend,   { isLoading: suspending   }] = useSuspendStudioMutation();
  const [unsuspend, { isLoading: unsuspending }] = useUnsuspendStudioMutation();

  // Support Impersonation
  const [impersonating, setImpersonating] = useState(false);
  const [impersonateReason, setImpersonateReason] = useState("");
  const [startImpersonation, { isLoading: startingImpersonation }] = useStartImpersonationMutation();

  // Subscription actions
  const [extending,  setExtending]  = useState(false);
  const [activating, setActivating] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [receipt,    setReceipt]    = useState<ActivationReceipt | null>(null);
  // D04: every other admin action here leaves a receipt too. A support session that just ended lands here with its
  // receipt in router state (ImpersonationBanner).
  const actionReceipt = useActionReceipt(receiptFromState(location.state));


  // Referral code generation
  const [generatingCode, setGeneratingCode] = useState(false);
  const [codeExpiresAt,  setCodeExpiresAt]  = useState("");
  const [generateCode,   { isLoading: generatingCode_ }] = useGenerateReferralCodeForStudioMutation();

  const codeMinDate = new Date();
  codeMinDate.setDate(codeMinDate.getDate() + 1);
  const codeMinDateStr = codeMinDate.toISOString().split("T")[0];

  const subKnown       = subKnowledge.kind === "known";
  const canExtendTrial = subKnown && TRIAL_EXTENDABLE.has(subStatus);
  const payment        = subKnowledge.kind === "known" ? paymentAction(subKnowledge.plan) : null;
  const canCancel      = subKnown && CANCELLABLE.has(subStatus);
  const anyExpanded    = extending || activating || confirming || confirmPlatform !== null || impersonating;

  const trialDate    = sub?.trialExpiresAt ?? studio?.trialExpiresAt ?? "";
  const trialExpired = trialDate ? new Date(trialDate) < new Date() : false;
  const showsRenews  = Boolean(sub?.currentPeriodEnd && sub.status === "Active" && !isSuspended);
  const unpaidLine   = sub && !isSuspended ? unpaidCashLine(sub) : null;
  const showsTrial   = Boolean(
    trialDate && (subStatus === "Trialing" || subStatus === "GracePeriod" || subStatus === "NoSubscription"),
  );

  async function executePlatform() {
    if (!studioId) return;
    try {
      const name = studio?.name ?? "The studio";
      if (confirmPlatform === "suspend") {
        // An empty body (a server from before W1 S4a, mid-deploy) reads as "nothing pending".
        const suspended = await suspend(studioId).unwrap();
        actionReceipt.show(suspendedSummary(name, suspended?.pokCancelPending === true), AUDIT_ACTIONS.studioSuspended, studioId);
      }
      if (confirmPlatform === "unsuspend") await unsuspend(studioId).unwrap();
      if (confirmPlatform === "unsuspend") actionReceipt.show(`${name} is reinstated.`, AUDIT_ACTIONS.studioUnsuspended, studioId);
    } catch (err) {
      toast.error(extractErrorMessage(err, confirmPlatform === "suspend" ? "Failed to suspend studio" : "Failed to reinstate studio"));
    }
    finally { setConfirmPlatform(null); }
  }

  async function handleImpersonate() {
    if (!studioId || impersonateReason.trim().length < 5) return;
    try {
      const result = await startImpersonation({ studioId, reasonCode: impersonateReason.trim() }).unwrap();
      dispatch(beginImpersonationSession({
        accessToken: result.accessToken,
        sessionId: result.sessionId,
        studioId: result.studioId,
        studioName: result.studioName,
        expiresAt: result.expiresAt,
        reason: impersonateReason.trim(),
      }));
      setImpersonating(false);
      setImpersonateReason("");
      navigate(SUPPORT_VIEW_HOME);
    } catch (err) {
      // The reason stays typed, so a retry doesn't need it again.
      toast.error(extractErrorMessage(err, "Failed to start impersonation session"));
    }
  }

  async function handleGenerateCode() {
    if (!studioId) return;
    try {
      const created = await generateCode({ studioId, expiresAt: codeExpiresAt || undefined }).unwrap();
      actionReceipt.show(
        `Referral code ${created.code} generated for ${studio?.name ?? "the studio"}.`,
        AUDIT_ACTIONS.referralCodeGenerated, studioId,
      );
      setGeneratingCode(false);
      setCodeExpiresAt("");
    } catch (err) {
      // The chosen expiry stays as typed (D04).
      toast.error(extractErrorMessage(err, "Failed to generate referral code"));
    }
  }

  if (studioLoading) {
    return (
      <div className="min-h-page bg-background">
        <div className="max-w-3xl mx-auto px-4 py-8 space-y-4">
          <Skeleton className="h-8 w-48" />
          <Skeleton className="h-40 w-full" />
          <Skeleton className="h-24 w-full" />
        </div>
      </div>
    );
  }

  if (isError || !studio) {
    // D02: a missing studio and a failed request are different things with different ways forward.
    const failure = describeLoadError(isError ? studioError : { status: 404, data: null }, "studio");
    return (
      <div className="min-h-page bg-background">
        <div className="max-w-3xl mx-auto px-4 py-16 text-center space-y-2">
          <p className="text-sm text-destructive-text" role="alert">{failure.message}</p>
          {failure.retryable && (
            <Button size="sm" variant="outline" className="h-8 text-xs" onClick={() => void refetchStudio()}>
              Try again
            </Button>
          )}
          <Link to={backTo} className="text-sm text-link hover:underline mt-2 inline-block">
            ← Back to Studios
          </Link>
        </div>
      </div>
    );
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Link
          to={backTo}
          className="flex items-center gap-1.5 text-sm text-muted-foreground hover:text-foreground transition-colors"
        >
          <ArrowLeft className="h-4 w-4" />
          Studios
        </Link>
        <span className="text-muted-foreground">/</span>
        <Building2 className="h-4 w-4" />
        <span className="font-semibold tracking-tight text-sm">{studio.name}</span>
      </header>

      <main className="max-w-5xl mx-auto px-4 py-6">
        {/* grid-cols-1 is load-bearing below page-lg (1100; slice 6c moved this side column from lg): without an explicit column the implicit track sizes to the
            widest item's max-content and drags the whole page wider than a phone (measured 539px at 390px). */}
        <div className="grid grid-cols-1 page-lg:grid-cols-[minmax(0,1fr)_288px] gap-4 page-lg:gap-6 page-lg:items-start">

          {/* Left column */}
          <div className="space-y-4">

            {/* ── Studio Info Card ──────────────────────────────────────────── */}
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-base font-semibold flex flex-wrap items-center gap-x-2 gap-y-1">
                  <span className="min-w-0 break-words">{studio.name}</span>
                  <span
                    className={`text-xs px-1.5 py-0.5 rounded-full font-medium ${STATUS_CLASSES[badgeStatus]}`}
                  >
                    {STATUS_LABELS[badgeStatus]}
                  </span>
                </CardTitle>
              </CardHeader>
              <CardContent className="pt-0 space-y-1.5">
                {/* Fixed 3×2 grid — always rendered */}
                <div className="grid grid-cols-2 gap-x-6 gap-y-1.5 text-xs">
                  <div>
                    <span className="text-muted-foreground">Slug</span>
                    <p className="font-mono">{studio.slug}</p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">City</span>
                    <p>{studio.city}</p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">Registered</span>
                    <p>{fmt(studio.createdAt)}</p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">Platform branding</span>
                    <p>{studio.showPlatformBranding ? "Shown" : "Hidden"}</p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">Discover listing</span>
                    <p>{discoverListingText(studio)}</p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">Plan</span>
                    <p>
                      {subStatus === "Trialing"
                        ? "In Trial"
                        : subStatus === "NoSubscription"
                        ? "None"
                        : (sub?.planName ?? "—")}
                    </p>
                  </div>
                  <div>
                    <span className="text-muted-foreground">Subscription status</span>
                    <div className="mt-0.5">
                      <span className={`text-xs px-1.5 py-0.5 rounded-full font-medium ${STATUS_CLASSES[badgeStatus]}`}>
                        {STATUS_LABELS[badgeStatus]}
                      </span>
                    </div>
                  </div>
                </div>

                {/* Conditional fields — only if at least one is present */}
                {(showsRenews || showsTrial) && (
                  <div className="border-t pt-3 grid grid-cols-2 gap-x-6 gap-y-1.5 text-xs">
                    {showsRenews && (
                      <div>
                        <span className="text-muted-foreground">{sub!.billedBy === "Cash" ? "Paid until" : "Renews"}</span>
                        <p>{formatTiraneDay(sub!.currentPeriodEnd)}</p>
                      </div>
                    )}
                    {unpaidLine && (
                      <div>
                        <span className="text-muted-foreground">Next month</span>
                        <p className="font-medium text-warning-text" data-testid="unpaid-cash">{unpaidLine}</p>
                      </div>
                    )}
                    {showsTrial && !showsRenews && <div />}
                    {showsTrial && (
                      <div>
                        <span className="text-muted-foreground">Trial expiry</span>
                        <p className="flex items-center gap-1.5 flex-wrap">
                          {formatTiraneDay(trialDate)}
                          {trialExpired && (
                            <span className="inline-flex items-center px-1.5 py-0.5 rounded-full text-[10px] font-medium bg-red-100 text-red-700 dark:bg-red-900/30 dark:text-red-300">
                              Expired
                            </span>
                          )}
                        </p>
                      </div>
                    )}
                    {!showsTrial && showsRenews && !unpaidLine && <div />}
                  </div>
                )}

                <div className="border-t pt-3">
                  <a
                    href={`/s/${studio.slug}`}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="inline-flex items-center gap-1.5 text-xs text-link hover:underline"
                  >
                    <ExternalLink className="h-3.5 w-3.5" />
                    View public portfolio
                  </a>
                </div>
              </CardContent>
            </Card>

            {/* ── Studio Overview Card ─────────────────────────────────────────── */}
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm">Studio Overview</CardTitle>
              </CardHeader>
              <CardContent className="pt-0">
                {summaryLoading ? (
                  <div className="space-y-3">
                    {/* Owner section skeleton */}
                    <div className="space-y-1.5">
                      <Skeleton className="h-3 w-10" />
                      <Skeleton className="h-4 w-32" />
                      <Skeleton className="h-3.5 w-44" />
                    </div>
                    {/* Metrics skeleton — 3 columns */}
                    <div className="border-t pt-3 grid grid-cols-3 gap-2 text-center">
                      <div className="flex flex-col items-center gap-1">
                        <Skeleton className="h-6 w-8" />
                        <Skeleton className="h-2.5 w-10" />
                      </div>
                      <div className="flex flex-col items-center gap-1">
                        <Skeleton className="h-6 w-8" />
                        <Skeleton className="h-2.5 w-10" />
                      </div>
                      <div className="flex flex-col items-center gap-1">
                        <Skeleton className="h-6 w-8" />
                        <Skeleton className="h-2.5 w-14" />
                      </div>
                    </div>
                  </div>
                ) : summary ? (
                  <div className="space-y-3">
                    {/* Owner */}
                    <div className="text-xs space-y-0.5">
                      <p className="text-[11px] text-muted-foreground font-medium uppercase">
                        Owner
                      </p>
                      <p className="font-medium">{summary.ownerDisplayName}</p>
                      {summary.ownerEmail !== "—" && (
                        <a
                          href={`mailto:${summary.ownerEmail}`}
                          className="text-link hover:underline"
                        >
                          {summary.ownerEmail}
                        </a>
                      )}
                      {summary.ownerEmail === "—" && (
                        <p className="text-muted-foreground">{summary.ownerEmail}</p>
                      )}
                      {summary.ownerTwoStep && (
                        <OwnerTwoStep
                          studioId={studio.id}
                          state={summary.ownerTwoStep}
                          onTurnedOff={() => actionReceipt.show(
                            `Two-step sign-in is off for the owner of ${studio.name}.`, AUDIT_ACTIONS.ownerTwoStepTurnedOff, studio.id)}
                        />
                      )}
                    </div>

                    {/* Metrics */}
                    <div className="border-t pt-3 grid grid-cols-3 text-center gap-2">
                      <div>
                        <p className="text-base font-semibold tabular-nums">{summary.artistCount}</p>
                        <p className="text-[10px] text-muted-foreground mt-0.5">Artists</p>
                      </div>
                      <div>
                        <p className="text-base font-semibold tabular-nums">{summary.clientCount}</p>
                        <p className="text-[10px] text-muted-foreground mt-0.5">Clients</p>
                      </div>
                      <div>
                        <p className="text-base font-semibold tabular-nums">{summary.appointmentCount}</p>
                        <p className="text-[10px] text-muted-foreground mt-0.5">Appointments</p>
                      </div>
                    </div>

                    {/* Recent refunds (A6, D07): a failed one shows its reason, invoice and next action as text. */}
                    <RecentRefundsList refunds={summary.recentRefunds ?? []} />
                  </div>
                ) : (
                  <p className="text-xs text-muted-foreground">Summary unavailable.</p>
                )}
              </CardContent>
            </Card>

            {/* ── Referral Codes Card ──────────────────────────────────────────── */}
            <Card>
              <CardHeader className="pb-2 flex-row items-center justify-between space-y-0">
                <CardTitle className="text-sm">Referral Codes</CardTitle>
                {!generatingCode && (
                  <Button
                    size="sm"
                    variant="outline"
                    className="h-7 text-xs gap-1"
                    onClick={() => setGeneratingCode(true)}
                  >
                    <Ticket className="h-3.5 w-3.5" />
                    Generate Code
                  </Button>
                )}
              </CardHeader>
              <CardContent className="pt-0 space-y-2">
                {generatingCode && (
                  <div className="pb-2 space-y-2 border-b">
                    <div className="space-y-1">
                      <Label htmlFor="detail-code-expires" className="text-xs">
                        Expiry date <span className="text-muted-foreground font-normal">(optional)</span>
                      </Label>
                      <input
                        id="detail-code-expires"
                        type="date"
                        min={codeMinDateStr}
                        value={codeExpiresAt}
                        onChange={(e) => setCodeExpiresAt(e.target.value)}
                        className="h-8 w-full rounded-md border border-input bg-background px-2 text-xs"
                      />
                    </div>
                    <p className="text-xs text-muted-foreground">
                      Generates an 8-character single-use code. Any existing active
                      code for this studio will be deactivated.
                    </p>
                    <div className="flex gap-2">
                      <Button
                        size="sm"
                        className="h-7 px-3 text-xs gap-1"
                        disabled={generatingCode_}
                        onClick={handleGenerateCode}
                      >
                        {generatingCode_ ? <Loader2 className="h-3 w-3 animate-spin" /> : "Generate"}
                      </Button>
                      <Button
                        size="sm"
                        variant="ghost"
                        className="h-7 px-3 text-xs"
                        onClick={() => { setGeneratingCode(false); setCodeExpiresAt(""); }}
                      >
                        Cancel
                      </Button>
                    </div>
                  </div>
                )}

                {codesLoading ? (
                  <div className="space-y-2">
                    <Skeleton className="h-16 w-full" />
                  </div>
                ) : studioReferralCodes.length === 0 ? (
                  <p className="text-xs text-muted-foreground">
                    No referral codes generated for this studio yet.
                  </p>
                ) : (
                  <div className="space-y-2">
                    {studioReferralCodes.map((code) => (
                      <ReferralCodeRow key={code.id} code={code} />
                    ))}
                  </div>
                )}
              </CardContent>
            </Card>

          </div>

          {/* Right column */}
          <div className="page-lg:sticky page-lg:top-[calc(var(--shell-top,0px)+4rem)]">
            {/* ── Actions Card ──────────────────────────────────────────────── */}
            <Card>
              <CardHeader className="pb-2">
                <CardTitle className="text-sm">Actions</CardTitle>
              </CardHeader>
              <CardContent className="pt-0 space-y-3">
                {receipt && <ActivationReceiptNotice receipt={receipt} onDismiss={() => setReceipt(null)} />}
                {actionReceipt.receipt && <ActionReceiptNotice receipt={actionReceipt.receipt} onDismiss={actionReceipt.dismiss} />}
                {subKnowledge.kind === "failed" && (
                  <div role="alert" className="rounded-md border border-dashed px-3 py-2 text-xs space-y-1">
                    <p>This studio's subscription couldn't be loaded, so the subscription actions are hidden until it is.</p>
                    <Button size="sm" variant="outline" className="h-7 text-xs" onClick={() => void subsQuery.refetch()}>
                      Retry loading the subscription
                    </Button>
                  </div>
                )}
                {subKnowledge.kind === "loading" && (
                  <p className="text-xs text-muted-foreground">Loading the subscription before offering its actions…</p>
                )}
                <div className="flex flex-wrap gap-2">
                  {/* 1. Extend trial */}
                  {!anyExpanded && canExtendTrial && (
                    <Button size="sm" variant="outline" className="h-9 text-xs gap-1"
                      onClick={() => setExtending(true)}>
                      <Clock className="h-3.5 w-3.5" />
                      {trialExpired ? "Grant extension" : "Extend Trial (+7 days)"}
                    </Button>
                  )}

                  {/* 2. Activate */}
                  {!anyExpanded && payment && (
                    <Button size="sm" className="h-9 text-xs gap-1"
                      variant={subStatus === "Active" || subStatus === "Trialing" ? "outline" : "default"}
                      onClick={() => setActivating(true)}>
                      <Banknote className="h-3.5 w-3.5" />
                      {payment}
                    </Button>
                  )}

                  {/* Impersonate — Support Impersonation, read-only, 45-minute session */}
                  {!anyExpanded && (
                    <Button size="sm" variant="outline" className="h-9 text-xs gap-1"
                      onClick={() => setImpersonating(true)}>
                      <Eye className="h-3.5 w-3.5" />
                      Impersonate
                    </Button>
                  )}

                  {/* 3. Suspend / Reactivate */}
                  {confirmPlatform ? (
                    <div className="flex flex-col gap-1.5 pt-2 border-t">
                      <p className="text-xs font-medium text-muted-foreground">
                        {confirmPlatform === "suspend" ? "Suspend this studio?" : "Reactivate this studio?"}
                      </p>
                      {confirmPlatform === "suspend" && (
                        <p className="text-xs text-muted-foreground">
                          This immediately hides the studio from Discover and closes the app for its owner, artists and
                          clients. They can still sign in, see that it's suspended and write to support.
                          If it pays by card through POK, its card plan is cancelled now, with no refund; after it's
                          reactivated, it's on the Free plan and subscribes again.
                        </p>
                      )}
                      <div className="flex items-center gap-2 mt-0.5">
                        <Button
                          size="sm"
                          variant={confirmPlatform === "suspend" ? "destructive" : "default"}
                          className="h-8 px-3 text-xs"
                          disabled={suspending || unsuspending}
                          onClick={executePlatform}
                        >
                          {(suspending || unsuspending)
                            ? <Loader2 className="h-3 w-3 animate-spin" />
                            : "Confirm"}
                        </Button>
                        <Button size="sm" variant="ghost" className="h-8 px-3 text-xs"
                          onClick={() => setConfirmPlatform(null)}>
                          Cancel
                        </Button>
                      </div>
                    </div>
                  ) : (
                    !anyExpanded && (
                      <Button
                        size="sm"
                        variant={isSuspended ? "default" : "ghost"}
                        className="h-9 text-xs gap-1"
                        onClick={() => setConfirmPlatform(isSuspended ? "unsuspend" : "suspend")}
                      >
                        {isSuspended
                          ? <><PlayCircle className="h-3.5 w-3.5" /> Reactivate Studio</>
                          : <><PauseCircle className="h-3.5 w-3.5" /> Suspend Studio</>}
                      </Button>
                    )
                  )}

                  {/* 4. Cancel Subscription (LAST) */}
                  {!anyExpanded && canCancel && (
                    <Button
                      size="sm" variant="outline"
                      className="h-9 text-xs gap-1 text-destructive-text border-destructive/40 hover:bg-destructive/10 hover:text-destructive-text"
                      onClick={() => setConfirming(true)}>
                      <XCircle className="h-3.5 w-3.5" />
                      Cancel Subscription
                    </Button>
                  )}
                </div>

                {/* Extend trial: the shared consequence review (D03) */}
                {extending && studioId && (
                  <ExtendTrialReview
                    studioId={studioId}
                    studioName={studio.name}
                    idSuffix="detail"
                    status={subStatus}
                    currentTrialEnd={trialDate || null}
                    onDone={(r) => { setExtending(false); actionReceipt.put(r); }}
                    onBack={() => setExtending(false)}
                  />
                )}

                {/* Activate (cash) form */}
                {activating && studioId && (
                  <CashActivationForm
                    studioId={studioId}
                    studioName={studio.name}
                    plans={plans}
                    idSuffix="detail"
                    knowledge={subKnowledge}
                    checking={subsQuery.isFetching}
                    onRecheck={() => void subsQuery.refetch()}
                    onClose={() => setActivating(false)}
                    onActivated={setReceipt}
                  />
                )}

                {/* Impersonate form */}
                {impersonating && (
                  <div className="pt-2 space-y-2 border-t">
                    <p className="text-xs font-medium text-muted-foreground">Impersonate — Support Session</p>
                    <p className="text-xs text-muted-foreground">
                      Opens a 45-minute, read-only view of this studio (appointments, artists,
                      basic client identity, studio settings). Client medical/PII and all
                      financial data stay hidden; no changes can be made while impersonating.
                    </p>
                    <div className="space-y-1">
                      <Label htmlFor="detail-impersonate-reason" className="text-xs">Reason</Label>
                      <Input
                        id="detail-impersonate-reason"
                        value={impersonateReason}
                        onChange={(e) => setImpersonateReason(e.target.value)}
                        placeholder="e.g. Investigating ticket #123"
                        className="h-8 text-xs"
                      />
                    </div>
                    <div className="flex gap-2">
                      <Button
                        size="sm" className="h-7 px-2 text-xs flex-1"
                        disabled={startingImpersonation || impersonateReason.trim().length < 5}
                        onClick={handleImpersonate}
                      >
                        {startingImpersonation ? <Loader2 className="h-3 w-3 animate-spin" /> : "Start impersonating"}
                      </Button>
                      <Button size="sm" variant="ghost" className="h-7 px-2 text-xs"
                        onClick={() => { setImpersonating(false); setImpersonateReason(""); }}>
                        Cancel
                      </Button>
                    </div>
                  </div>
                )}

                {/* Cancel subscription: the shared consequence review (D03), including the refund rule (§2.5). */}
                {confirming && studioId && (
                  <CancelSubscriptionReview
                    studioId={studioId}
                    studioName={studio.name}
                    idSuffix="detail"
                    onDone={(r) => { setConfirming(false); actionReceipt.put(r); }}
                    onBack={() => setConfirming(false)}
                  />
                )}
              </CardContent>
            </Card>
          </div>

        </div>
      </main>
    </div>
  );
}
