import { useEffect, useMemo, useState } from "react";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useNavigate, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { Pencil, Plus, Search, Trash2, Users } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { MoneyInput } from "@/shared/components/ui/money-input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useResultCountAnnouncement } from "@/shared/hooks/useResultCountAnnouncement";
import {
  Dialog, DialogContent, DialogDescription, DialogFooter,
  DialogHeader, DialogTitle,
} from "@/shared/components/ui/dialog";
import { RecordLink } from "@/shared/components/RecordLink";
import { RECORD_ACTIONS } from "@/shared/components/recordLinkContract";
import { DataTable } from "@/shared/components/DataTable";
import type { ColumnDef } from "@/shared/components/DataTable";
import { SpecializationsField } from "@/shared/components/SpecializationsField";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { usePermission } from "@/shared/hooks/usePermission";
import { useAppSelector } from "@/app/hooks";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { currencyLabel } from "@/shared/utils/formatCurrency";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import {
  useGetArtistsQuery, useDeleteArtistMutation,
  useGetMyArtistQuery, useCreateOwnArtistProfileMutation,
} from "../artistsApi";
import { useGetPlanUsageQuery } from "@/features/billing/billingApi";
import type { ArtistResponse } from "../artistsApi";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";

function specializationLabel(style: string): string {
  return TATTOO_STYLE_OPTIONS.find((o) => o.value === style)?.label ?? style;
}

function ArtistRowSkeleton() {
  return (
    <div
      className="flex items-center gap-3 px-3 py-3 border-b"
      aria-hidden="true"
    >
      <Skeleton className="h-7 w-7 rounded-full shrink-0" />
      <div className="flex-1 space-y-1.5">
        <Skeleton className="h-3.5 w-32" />
        <Skeleton className="h-3 w-44 opacity-60" />
      </div>
      <div className="flex items-center gap-1">
        <Skeleton className="h-5 w-16 rounded-full" />
        <Skeleton className="h-5 w-14 rounded-full" />
      </div>
    </div>
  );
}

export function ArtistListPage() {
  const navigate  = useNavigate();
  const [searchParams, setSearchParams] = useSearchParams();
  const canManage = usePermission(Role.Owner);
  const [inputValue, setInputValue] = useState("");
  const [search, setSearch]         = useState<string | undefined>(undefined);

  useEffect(() => {
    const id = setTimeout(() => setSearch(inputValue.trim() || undefined), 300);
    return () => clearTimeout(id);
  }, [inputValue]);

  const { data: artists, isLoading, isFetching, isError } = useGetArtistsQuery(search);
  const { currency: studioCurrency } = useStudioCurrency();
  const errorMessage = useSuspensionAwareError(isError, "Failed to load artists. Please try again.");
  // Plan usage endpoint is OwnerOnly — skip for artist role to avoid a guaranteed 403.
  const { data: usage } = useGetPlanUsageQuery(undefined, { skip: !canManage });
  const [deleteArtist, { isLoading: isDeletingArtist }] = useDeleteArtistMutation();
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null);
  const [selectedSpec, setSelectedSpec]       = useState<string | null>(null);

  const currentUserName = useAppSelector((s) => s.auth.user?.name);
  const { data: myArtist, isLoading: myArtistLoading, isError: myArtistError } =
    useGetMyArtistQuery(undefined, { skip: !canManage });
  // RTK Query only tags a query's cache entry on success — a 404 (no profile) is never
  // tagged "Artist", so deleting an existing profile does invalidate/refetch this query, but
  // that refetch's own failure leaves `data` holding the stale pre-delete artist rather than
  // clearing it. Must check isError explicitly, or this CTA stays hidden after a delete.
  const hasNoArtistProfile = myArtistError || !myArtist;
  const [createOwnArtistProfile, { isLoading: isEnabling }] = useCreateOwnArtistProfileMutation();
  const [becomeArtistOpen, setBecomeArtistOpen] = useState(false);
  const [baFirstName, setBaFirstName]           = useState(currentUserName ?? "");
  const [baLastName, setBaLastName]             = useState("");
  const [baSpecializations, setBaSpecializations] = useState<string[]>([]);
  const [baHourlyRate, setBaHourlyRate]         = useState("");

  // Guided onboarding: OwnerLayout redirects a solo owner with no artist profile of their
  // own here with ?onboarding=1 — auto-open the same "Enable my artist profile" dialog
  // instead of requiring them to find and click the CTA themselves.
  useEffect(() => {
    if (searchParams.get("onboarding") === "1" && !myArtistLoading && hasNoArtistProfile) {
      // Syncing from the URL (an external source) — same accepted pattern as elsewhere
      // in this codebase (e.g. AdminStudioListPage, PortfolioFeed).
      // eslint-disable-next-line react-hooks/set-state-in-effect
      setBecomeArtistOpen(true);
      const next = new URLSearchParams(searchParams);
      next.delete("onboarding");
      setSearchParams(next, { replace: true });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [searchParams, myArtistLoading, hasNoArtistProfile]);

  async function onEnableOwnArtistProfile() {
    try {
      const result = await createOwnArtistProfile({
        firstName:       baFirstName.trim(),
        lastName:        baLastName.trim(),
        specializations: baSpecializations.length > 0 ? baSpecializations : null,
        hourlyRate:      baHourlyRate.trim() ? Number(baHourlyRate) : null,
      }).unwrap();
      toast.success("Your artist profile is ready.");
      setBecomeArtistOpen(false);
      navigate(`/artists/${result.id}`);
    } catch (err: unknown) {
      const message =
        (err as { data?: { message?: string } } | undefined)?.data?.message
        ?? "Failed to enable your artist profile.";
      toast.error(message);
    }
  }

  const allSpecs = useMemo<string[]>(() => {
    if (!artists) return [];
    const set = new Set<string>();
    artists.forEach((a) => a.specializations.forEach((s) => set.add(s)));
    return [...set].sort();
  }, [artists]);

  const filteredArtists = useMemo<ArtistResponse[]>(() => {
    if (!artists) return [];
    if (!selectedSpec) return artists;
    return artists.filter((a) => a.specializations.includes(selectedSpec));
  }, [artists, selectedSpec]);
  const resultAnnouncement = useResultCountAnnouncement({
    queryKey: `${search ?? ""}|${selectedSpec ?? ""}`,
    count:    filteredArtists.length,
    settled:  !isFetching && !isError,
    noun:     { one: "artist", many: "artists" },
  });

  useEffect(() => {
    // eslint-disable-next-line react-hooks/set-state-in-effect
    setSelectedSpec(null);
  }, [search]);

  const hasArtists = (artists?.length ?? 0) > 0;

  const tableEmptyMessage = search
    ? `No artists match "${search}".`
    : selectedSpec
    ? `No artists with "${specializationLabel(selectedSpec)}" specialization.`
    : "No artists in this studio yet.";

  const columns: ColumnDef<ArtistResponse>[] = [
    {
      header: "Name",
      cell: (a) => (
        <div className="flex items-center gap-2">
          <div className="h-7 w-7 rounded-full bg-muted flex items-center justify-center text-xs font-medium shrink-0 select-none">
            {a.firstName[0]?.toUpperCase()}{a.lastName[0]?.toUpperCase()}
          </div>
          <RecordLink to={`/artists/${a.id}`} className="font-medium">
            {a.firstName} {a.lastName}
          </RecordLink>
        </div>
      ),
    },
    { header: "Email", accessorKey: "email" },
    {
      header: "Specializations",
      cell: (a) => {
        if (a.specializations.length === 0) {
          return <span className="text-muted-foreground">—</span>;
        }
        return (
          <div className="flex flex-wrap gap-1">
            {a.specializations.map((spec) => (
              <span
                key={spec}
                className="rounded-full bg-muted px-1.5 py-0.5 text-xs font-medium"
              >
                {specializationLabel(spec)}
              </span>
            ))}
          </div>
        );
      },
    },
    {
      header: "",
      cell: (a) => (
        <div className="flex items-center justify-end gap-1" data-record-actions>
          <Button
            variant="ghost"
            size="sm"
            className="h-7 text-xs gap-1"
            onClick={() => navigate(`/artists/${a.id}`)}
          >
            <Pencil className="h-3 w-3" />
            Edit
          </Button>

          {canManage && (
            confirmDeleteId === a.id ? (
              <div className="flex items-center gap-1.5">
                <span className="text-xs text-destructive-text whitespace-nowrap">
                  Delete {a.firstName} {a.lastName}?
                </span>
                <Button
                  variant="ghost"
                  size="sm"
                  className="h-6 text-xs"
                  onClick={() => setConfirmDeleteId(null)}
                >
                  Cancel
                </Button>
                <SubscriptionGatedButton
                  variant="destructive"
                  size="sm"
                  className="h-6 text-xs"
                  disabled={isDeletingArtist}
                  onClick={async () => {
                    try {
                      await deleteArtist(a.id).unwrap();
                      toast.success("Artist deleted.");
                    } catch (err: unknown) {
                      const message =
                        (err as { data?: { message?: string } } | undefined)?.data?.message
                        ?? "Failed to delete artist.";
                      toast.error(message);
                    }
                    setConfirmDeleteId(null);
                  }}
                >
                  {isDeletingArtist ? "Deleting…" : "Confirm"}
                </SubscriptionGatedButton>
              </div>
            ) : (
              <SubscriptionGatedButton
                variant="ghost"
                size="sm"
                className="h-7 text-xs gap-1 text-destructive-text hover:text-destructive-text hover:bg-destructive/10"
                onClick={() => setConfirmDeleteId(a.id)}
              >
                <Trash2 className="h-3 w-3" />
                Delete
              </SubscriptionGatedButton>
            )
          )}
        </div>
      ),
    },
  ];

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center justify-between px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <Users className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Artists</span>
        </div>
        <div className="flex items-center gap-3">
          {artists && (
            <div className="flex items-center gap-1.5 text-xs text-muted-foreground">
              <Users className="h-3.5 w-3.5" />
              <span>{artists.length} artist{artists.length !== 1 ? "s" : ""}</span>
            </div>
          )}
          {canManage && usage && usage.artists.max !== null && (
            <span
              className={cn(
                "text-xs",
                usage.artists.current >= usage.artists.max
                  ? "text-warning-text dark:text-amber-400 font-medium"
                  : "text-muted-foreground",
              )}
            >
              {usage.artists.current} of {usage.artists.max} artists used
            </span>
          )}
          {canManage && (isLoading || hasArtists || !!search) && (
            <SubscriptionGatedButton size="sm" onClick={() => navigate("/artists/new")} className="gap-1.5" data-support-target="new-artist">
              <Plus className="h-3.5 w-3.5" />
              New Artist
            </SubscriptionGatedButton>
          )}
        </div>
      </header>

      <main className="max-w-4xl mx-auto px-4 py-6 space-y-4">
        <div className="relative">
          <Search className="absolute left-3 top-1/2 -translate-y-1/2 h-4 w-4 text-muted-foreground pointer-events-none" />
          <Input
            placeholder="Search by name or email…"
            value={inputValue}
            onChange={(e) => setInputValue(e.target.value)}
            className="pl-9"
          />
        </div>

        {canManage && !myArtistLoading && hasNoArtistProfile && (
          <div className="flex items-center justify-between gap-3 rounded-lg border bg-muted/30 px-4 py-3">
            <div>
              <p className="text-sm font-medium">Also work as an artist?</p>
              <p className="text-xs text-muted-foreground">
                Enable your own artist profile — no second account needed.
              </p>
            </div>
            <SubscriptionGatedButton
              size="sm"
              variant="outline"
              data-tour="owner-become-artist-cta"
              data-support-target="enable-my-artist-profile"
              onClick={() => setBecomeArtistOpen(true)}
            >
              Enable my artist profile
            </SubscriptionGatedButton>
          </div>
        )}

        <LiveAnnouncement message={resultAnnouncement} />

        {isLoading && (
          <div className="space-y-0">
            {Array.from({ length: 6 }).map((_, i) => (
              <ArtistRowSkeleton key={i} />
            ))}
          </div>
        )}

        {errorMessage && (
          <p className="text-center text-sm text-destructive-text py-16" role="alert">
            {errorMessage}
          </p>
        )}

        {/* Rich empty state — only when there are zero artists and no search is active */}
        {!isLoading && !isError && !hasArtists && !search && (
          <div className="flex flex-col items-center gap-3 py-16 text-center">
            <Users className="h-8 w-8 text-muted-foreground/40" />
            <p className="text-sm font-medium">No artists yet</p>
            <p className="text-xs text-muted-foreground">
              Add your first artist to get started.
            </p>
            {canManage && (
              <SubscriptionGatedButton
                size="sm"
                onClick={() => navigate("/artists/new")}
                className="gap-1.5 mt-1"
                data-support-target="new-artist"
              >
                <Plus className="h-3.5 w-3.5" />
                New Artist
              </SubscriptionGatedButton>
            )}
          </div>
        )}

        {/* Spec filter pills + table — when artists exist or a search is active */}
        {!isLoading && !isError && (hasArtists || !!search) && (
          <>
            {allSpecs.length > 0 && (
              <div className="flex flex-wrap items-center gap-2" aria-label="Filter by specialization">
                {allSpecs.map((spec) => (
                  <button
                    key={spec}
                    type="button"
                    aria-pressed={selectedSpec === spec}
                    onClick={() => setSelectedSpec(selectedSpec === spec ? null : spec)}
                    className={cn(
                      "rounded-full border px-3 py-0.5 text-xs font-medium transition-colors",
                      selectedSpec === spec
                        ? "border-foreground bg-foreground text-background"
                        : "border-border bg-background text-muted-foreground hover:border-foreground hover:text-foreground",
                    )}
                  >
                    {specializationLabel(spec)}
                  </button>
                ))}
              </div>
            )}

            <DataTable<ArtistResponse>
              columns={columns}
              data={filteredArtists}
              keyExtractor={(a) => a.id}
              rowHref={(a) => `/artists/${a.id}`}
              emptyMessage={tableEmptyMessage}
              mobileCard={(a) => (
                <div className="space-y-2">
                  <div className="flex items-center gap-2">
                    <div className="h-8 w-8 rounded-full bg-muted flex items-center justify-center text-xs font-medium shrink-0 select-none">
                      {a.firstName[0]?.toUpperCase()}{a.lastName[0]?.toUpperCase()}
                    </div>
                    <div className="min-w-0">
                      <p className="font-medium truncate">
                        <RecordLink to={`/artists/${a.id}`} stretched>{a.firstName} {a.lastName}</RecordLink>
                      </p>
                      <p className="text-xs text-muted-foreground truncate">{a.email}</p>
                    </div>
                  </div>
                  {a.specializations.length > 0 && (
                    <div className="flex flex-wrap gap-1">
                      {a.specializations.map((spec) => (
                        <span key={spec} className="rounded-full bg-muted px-1.5 py-0.5 text-xs font-medium">{specializationLabel(spec)}</span>
                      ))}
                    </div>
                  )}
                  <div data-record-actions className={cn("flex items-center justify-end gap-1 pt-1", RECORD_ACTIONS)}>
                    <Button variant="ghost" size="sm" className="h-8 text-xs gap-1" onClick={() => navigate(`/artists/${a.id}`)}>
                      <Pencil className="h-3.5 w-3.5" /> Edit
                    </Button>
                    {canManage && (
                      confirmDeleteId === a.id ? (
                        <div className="flex items-center gap-1.5">
                          <Button variant="ghost" size="sm" className="h-8 text-xs" onClick={() => setConfirmDeleteId(null)}>Cancel</Button>
                          <SubscriptionGatedButton variant="destructive" size="sm" className="h-8 text-xs" disabled={isDeletingArtist} onClick={async () => {
                            try { await deleteArtist(a.id).unwrap(); toast.success("Artist deleted."); }
                            catch (err: unknown) {
                              const message = (err as { data?: { message?: string } } | undefined)?.data?.message ?? "Failed to delete artist.";
                              toast.error(message);
                            }
                            setConfirmDeleteId(null);
                          }}>
                            {isDeletingArtist ? "Deleting…" : "Confirm"}
                          </SubscriptionGatedButton>
                        </div>
                      ) : (
                        <SubscriptionGatedButton variant="ghost" size="sm" className="h-8 text-xs gap-1 text-destructive-text hover:text-destructive-text hover:bg-destructive/10" onClick={() => setConfirmDeleteId(a.id)}>
                          <Trash2 className="h-3.5 w-3.5" /> Delete
                        </SubscriptionGatedButton>
                      )
                    )}
                  </div>
                </div>
              )}
            />
          </>
        )}
      </main>

      <Dialog open={becomeArtistOpen} onOpenChange={setBecomeArtistOpen}>
        <DialogContent>
          <DialogHeader>
            <DialogTitle>Enable your artist profile</DialogTitle>
            <DialogDescription>
              This uses your existing owner login — no new email or password. You'll be selectable
              when booking or scheduling appointments, just like any other artist.
            </DialogDescription>
          </DialogHeader>
          <div className="space-y-3">
            <div className="grid grid-cols-2 gap-3">
              <div className="space-y-1.5">
                <Label htmlFor="ba-first-name">First name</Label>
                <Input id="ba-first-name" value={baFirstName} onChange={(e) => setBaFirstName(e.target.value)} />
              </div>
              <div className="space-y-1.5">
                <Label htmlFor="ba-last-name">Last name</Label>
                <Input id="ba-last-name" value={baLastName} onChange={(e) => setBaLastName(e.target.value)} />
              </div>
            </div>
            <div className="space-y-1.5">
              <Label htmlFor="ba-specializations">Specializations (optional)</Label>
              <SpecializationsField id="ba-specializations" value={baSpecializations} onChange={setBaSpecializations} />
            </div>
            <div className="space-y-1.5">
              <Label htmlFor="ba-hourly-rate">
                Hourly rate{studioCurrency ? ` (${currencyLabel(studioCurrency)}, optional)` : " (optional)"}
              </Label>
              {studioCurrency ? (
                <MoneyInput
                  id="ba-hourly-rate"
                  currency={studioCurrency}
                  value={baHourlyRate}
                  onChange={(e) => setBaHourlyRate(e.target.value)}
                />
              ) : (
                <Input
                  id="ba-hourly-rate"
                  type="number"
                  step="0.01"
                  min="0"
                  value={baHourlyRate}
                  onChange={(e) => setBaHourlyRate(e.target.value)}
                />
              )}
            </div>
            {/* TODO(marketing) */}
            <p className="text-sm text-muted-foreground">
              You start with the studio's opening hours. Change them under Availability.
            </p>
          </div>
          <DialogFooter>
            <Button variant="outline" onClick={() => setBecomeArtistOpen(false)} disabled={isEnabling}>
              Cancel
            </Button>
            <SubscriptionGatedButton
              onClick={() => void onEnableOwnArtistProfile()}
              disabled={isEnabling || !baFirstName.trim() || !baLastName.trim()}
            >
              {isEnabling ? "Enabling…" : "Enable my artist profile"}
            </SubscriptionGatedButton>
          </DialogFooter>
        </DialogContent>
      </Dialog>
    </div>
  );
}
