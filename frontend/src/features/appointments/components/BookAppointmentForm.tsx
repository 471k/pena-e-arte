import { useEffect, useMemo, useState } from "react";
import { Link, useLocation, useSearchParams } from "react-router-dom";
import { useForm, Controller, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { toast } from "sonner";
import * as SelectPrimitive from "@radix-ui/react-select";
import {
  AlertCircle, Banknote, Check, CheckCircle2, Loader2,
} from "lucide-react";
import { Button }   from "@/shared/components/ui/button";
import { Input }    from "@/shared/components/ui/input";
import { Textarea } from "@/shared/components/ui/textarea";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import {
  Select, SelectContent, SelectItem,
  SelectTrigger, SelectValue,
} from "@/shared/components/ui/select";
import { useAppSelector }  from "@/app/hooks";
import { useCurrentUser }  from "@/shared/hooks/useCurrentUser";
import { usePresignedUpload } from "@/shared/hooks/usePresignedUpload";
import { UPLOAD_SIZE_HINT } from "@/shared/uploads/uploadLimits";
import { useCategorizedImageUpload, ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";
import { useDebouncedSlotCheckArgs } from "@/shared/hooks/useDebouncedSlotCheckArgs";
import { cn }              from "@/shared/utils/cn";
import { Money }           from "@/shared/components/Money";
import { InitialsGlyph }   from "@/shared/components/InitialsGlyph";
import type { MoneyStudio } from "@/shared/hooks/useEurAllRate";
import { useStudioCurrency } from "@/shared/hooks/useStudioCurrency";
import { generateUuid }    from "@/shared/utils/uuid";
import {
  checkStudioTime, studioTimeProblem, studioWallDate, studioWallInstant, studioZoneFrom, toStudioInputValue,
  type WallDate,
} from "@/shared/utils/studioDay";
import type { StudioZone } from "@/shared/utils/formatInStudioTimezone";
import { StudioDateTimeNote } from "@/shared/components/StudioDateTimeNote";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { bodyZonesInWords } from "@/features/clients/components/BodyMap";
import { Role }            from "@/shared/types/roles";
import { skipToken } from "@reduxjs/toolkit/query";
import {
  useCreateAppointmentMutation,
  useCheckSlotAvailabilityQuery,
  useGetAvailableSlotsQuery,
} from "../appointmentsApi";
import { SlotPicker } from "./SlotPicker";
import { cardDepositDateLimit, isAfterLatestStart, isSlotTaken, slotLimitNote, slotRange } from "../slotList";
import { FormErrorSummary, type FormErrorItem } from "@/shared/components/FormErrorSummary";
import { UnsavedChangesGuard } from "@/shared/components/UnsavedChangesGuard";
import { extraErrorItem, rhfErrorItems } from "@/shared/utils/formErrorItems";
import { useRequestCatalogDesignMutation } from "@/features/designs/designsApi";
import { useGetArtistsQuery }                     from "@/features/artists/artistsApi";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { useGetClientsQuery, useGetMyClientQuery } from "@/features/clients/clientsApi";
import { useGetDepositRulesQuery }                from "@/features/deposit-rules/depositRulesApi";
import { useGetServicesQuery }                    from "@/features/services/servicesApi";
import { useGetPublicStudioQuery }                from "@/features/public/publicApi";
import { useEnsureActiveStudio }                  from "@/features/auth/useEnsureActiveStudio";
import { ConfirmEmailFirst }                      from "@/features/auth/components/ConfirmEmailFirst";
import { isEmailNotConfirmed }                    from "@/shared/utils/apiError";
import { PaymentMethodSelector }                  from "@/features/payments/components/PaymentMethodSelector";
import { NotifyMeDialog }                         from "@/features/waitlist/components/NotifyMeDialog";
import { WaitlistClaimNotice }                    from "@/features/waitlist/components/WaitlistClaimNotice";
import { DraftRestoreNotice, type DraftNoticeState } from "./DraftRestoreNotice";
import { readBookingLinkChoice, useApplyBookingLink } from "../bookingLink";
import { readFlashDesignHandoff } from "../flashDesignHandoff";
import { sessionDescription, studioTimesHint, useOnlyArtist } from "../onlyArtist";
import { draftPayload, readDraft, type BookingDraftImage, type BookingDraftResponse } from "../bookingDraft";
import { useDeleteMyBookingDraftMutation, useGetMyBookingDraftQuery, useSaveMyBookingDraftMutation } from "../appointmentsApi";
import { readWaitlistClaimHandoff, claimHandoffDefaults, claimHandoffScheduledAt } from "@/features/waitlist/waitlistClaim";
import { useGetMyPackagePurchasesQuery }          from "@/features/session-packages/packagesApi";
import { useGetMyReferralRewardsQuery }           from "@/features/client-referrals/clientReferralsApi";
import { SlotAvailabilityIndicator }              from "./SlotAvailabilityIndicator";
import { FieldLabel }                             from "./FieldLabel";
import { ServiceChoiceSelect }                    from "./ServiceChoiceSelect";
import { describeSessionLength }                  from "../sessionLength";
import { estimateDeposit }                        from "../depositEstimate";
import {
  BookingReview, BookingSection, DepositReviewValue, OptionalCodes, type ReviewGroup,
} from "./BookingSections";
import { useBookingSections } from "./useBookingSections";
import { FlashDesignNotice } from "./FlashDesignNotice";
import { TattooIntakeFields } from "./TattooIntakeFields";
import { validateTattooIntake, type TattooIntakeValues } from "./tattooIntakeValidation";
import { CategorizedImagesField } from "./CategorizedImagesField";
import { DesiredPlacementField }                  from "./DesiredPlacementField";
import { AppointmentAttachmentCategory } from "../appointment.types";
import type { AppointmentResponse } from "../appointment.types";
import { MAX_IMAGES_PER_CATEGORY } from "../appointmentImages";
import type { ArtistResponse }      from "@/features/artists/artistsApi";
import type { DepositRuleResponse } from "@/features/deposit-rules/depositRule.types";

// ── Constants ────────────────────────────────────────────────────────────────

const VALID_DURATIONS = [30, 45, 60, 90, 120, 180, 240, 300, 360, 480] as const;

const MAX_REFERENCE_IMAGES = MAX_IMAGES_PER_CATEGORY;

const DURATION_OPTIONS: { value: number; label: string }[] = [
  { value: 30,  label: "30 min — Touch-up" },
  { value: 45,  label: "45 min" },
  { value: 60,  label: "1 hour" },
  { value: 90,  label: "1.5 hours" },
  { value: 120, label: "2 hours" },
  { value: 180, label: "3 hours" },
  { value: 240, label: "4 hours" },
  { value: 300, label: "5 hours" },
  { value: 360, label: "6 hours" },
  { value: 480, label: "Full day (8 h)" },
];

// The review's date and time, on the studio's clock (formatStudioTime adds the zone; never the browser's).
const REVIEW_TIME_FORMAT: Intl.DateTimeFormatOptions = {
  weekday: "short", day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit",
};

// Long free text is shortened in the review; the section above holds the whole of it.
function clip(text: string, max = 160): string {
  return text.length > max ? `${text.slice(0, max - 1).trimEnd()}…` : text;
}

// ── Schema ───────────────────────────────────────────────────────────────────

const schema = z.object({
  artistId:        z.string().nullable(),
  bookAnyArtist:   z.boolean(),
  clientId:        z.string().min(1, "Select a client"),
  // Read on the studio's wall clock, so "in the future" and "exists" need the studio's zone: onSubmit
  // checks them with checkStudioTime (S01). The schema can only say a value was picked.
  scheduledAt:     z.string().min(1, "Select date and time"),
  // A picked service overrides this with its own DurationMinutes (which need not be one
  // of VALID_DURATIONS) — the "must be a preset duration" rule below only applies when no
  // service is selected, matching server-side (CreateAppointmentCommand ignores this field
  // entirely once a service is picked).
  durationMinutes: z.number().int().positive("Select a valid appointment duration"),
  serviceId:       z.string().nullable().optional(),
  promoCode:       z.string().optional(),
  notes:           z.string().optional(),
}).refine(
  (data) => data.bookAnyArtist || (!!data.artistId && data.artistId.length > 0),
  { message: "Select an artist", path: ["artistId"] },
).superRefine((data, ctx) => {
  if (!data.serviceId && !(VALID_DURATIONS as readonly number[]).includes(data.durationMinutes)) {
    ctx.addIssue({
      code: z.ZodIssueCode.custom,
      message: "Select a valid appointment duration",
      path: ["durationMinutes"],
    });
  }
});

type FormValues = z.infer<typeof schema>;

// ── Sub-components ────────────────────────────────────────────────────────────

function ArtistAvatar({ artist }: { artist: ArtistResponse }) {
  const initials = `${artist.firstName[0] ?? ""}${artist.lastName[0] ?? ""}`.toUpperCase();
  const [imageFailed, setImageFailed] = useState(false);

  if (artist.avatarUrl && !imageFailed) {
    return (
      <img
        src={artist.avatarUrl}
        alt=""
        aria-hidden="true"
        className="h-6 w-6 rounded-full object-cover shrink-0"
        onError={() => setImageFailed(true)}
      />
    );
  }

  return (
    <InitialsGlyph
      initials={initials}
      className="h-6 w-6 rounded-full bg-primary/20 text-link
                 text-[9px] font-semibold flex items-center justify-center shrink-0"
    />
  );
}

// Use the Radix primitive directly so ItemText wraps only the name (not avatar initials/spec)
function ArtistSelectItem({ artist }: { artist: ArtistResponse }) {
  return (
    <SelectPrimitive.Item
      value={artist.id}
      className="relative flex w-full cursor-default select-none items-center rounded-sm
                 py-1.5 pl-8 pr-2 text-sm outline-none focus:outline-hidden
                 focus:bg-accent focus:text-accent-foreground
                 data-[disabled]:pointer-events-none data-[disabled]:opacity-50"
    >
      <span className="absolute left-2 flex h-3.5 w-3.5 items-center justify-center">
        <SelectPrimitive.ItemIndicator>
          <Check className="h-4 w-4" />
        </SelectPrimitive.ItemIndicator>
      </span>
      <span className="flex items-center gap-2">
        <ArtistAvatar artist={artist} />
        <span className="flex flex-col">
          <SelectPrimitive.ItemText>
            {artist.firstName} {artist.lastName}
          </SelectPrimitive.ItemText>
          {artist.specializations.length > 0 && (
            <span aria-hidden="true" className="text-[10px] text-muted-foreground truncate max-w-[180px]">
              {artist.specializations.map((s) => TATTOO_STYLE_OPTIONS.find((o) => o.value === s)?.label ?? s).join(", ")}
            </span>
          )}
        </span>
      </span>
    </SelectPrimitive.Item>
  );
}

// ── Main component ────────────────────────────────────────────────────────────

export function BookAppointmentForm() {
  const user = useCurrentUser();
  const role = useAppSelector((s) => s.auth.role);
  const { currency: studioCurrency, countryCode: studioCountry } = useStudioCurrency();

  const isClientRole = role === Role.Client;
  const isStaffRole  = role === Role.Artist || role === Role.Owner || role === Role.Admin;
  const tenantId     = useAppSelector((s) => s.auth.tenantId);

  // A logged-in client can arrive here from a DIFFERENT studio's public page
  // (?studio=<slug>) than the one their session is currently scoped to — resolve
  // the slug and switch the active studio before fetching anything tenant-scoped,
  // otherwise the form silently books at the wrong studio (the bug this fixes).
  const [searchParams] = useSearchParams();
  const studioSlug = searchParams.get("studio");

  // Arriving from a studio's public "Flash" catalog via "Book this design" — see
  // FlashCatalogCard in ArtistPortfolioPage.tsx. Booking then goes through
  // RequestCatalogDesignCommand instead of the normal create-appointment path.
  const location = useLocation();
  const flashDesign = readFlashDesignHandoff(location.state);
  // C09: arriving from a waitlist claim page — prefill the offered slot and pass the claim token on.
  const waitlistClaim = readWaitlistClaimHandoff(location.state);

  const {
    data:       targetStudio,
    isFetching: resolvingStudioSlug,
    isError:    studioLookupFailed,
  } = useGetPublicStudioQuery(studioSlug ?? "", { skip: !studioSlug });
  // The studio being booked carries its own currency — use it first. "My studio" is refetched while
  // the session switches to that studio, so right after arriving via ?studio=<slug> it can still be
  // empty, which used to show the deposit as a bare number ("1234.", G-2).
  const bookingCurrency = targetStudio?.currency ?? studioCurrency;
  // The date & time is read on the zone of the studio being booked (S01): the one named by ?studio=<slug>
  // when there is one (the session may not have switched to it yet), else the session's own studio. Never
  // the viewer's browser zone.
  const { zone: sessionZone, retry: retrySessionZone } = useStudioZone();
  const zone: StudioZone = studioSlug ? studioZoneFrom(targetStudio?.timezone, studioLookupFailed) : sessionZone;
  const studioTz = zone.status === "ready" ? zone.timeZone : null;
  // With the currency, the studio's country decides whether lek is shown next to euro (AL + EUR only).
  const bookingStudio: MoneyStudio = {
    countryCode: targetStudio?.countryCode ?? studioCountry,
    currency:    bookingCurrency,
  };

  const { isSwitching, error: switchError, ensure } = useEnsureActiveStudio();
  const [switchAttempted, setSwitchAttempted] = useState(false);
  const [switchFailed,    setSwitchFailed]    = useState(false);
  // A studio that already has this email on file lets the client in once it's confirmed, so that is worth another try.
  const emailConfirmed = user?.emailVerified !== false;

  useEffect(() => {
    if (!studioSlug || !targetStudio) return;
    let cancelled = false;
    ensure(targetStudio.studioId).then((success) => {
      if (cancelled) return;
      setSwitchFailed(!success);
      setSwitchAttempted(true);
    });
    return () => { cancelled = true; };
  }, [studioSlug, targetStudio, ensure, emailConfirmed]);

  // Blocks all tenant-scoped queries below until we're certain the session is
  // scoped to the right studio (or there was never a studio to switch to).
  const studioReady = !studioSlug || (switchAttempted && !switchFailed);

  const { data: artists,      isLoading: loadingArtists } = useGetArtistsQuery(undefined, {
    skip: !studioReady,
  });
  const { data: clients,      isLoading: loadingClients } = useGetClientsQuery(undefined, {
    skip: isClientRole || !studioReady,
  });
  const { data: myClient }     = useGetMyClientQuery(undefined, { skip: !isClientRole || !studioReady });
  const { data: depositRules } = useGetDepositRulesQuery(undefined, { skip: !studioReady });
  const { data: services }     = useGetServicesQuery(undefined, { skip: !studioReady });
  const { data: myPackagePurchases } = useGetMyPackagePurchasesQuery(undefined, { skip: !isClientRole || !studioReady });
  const usablePackages = (myPackagePurchases ?? []).filter((p) => p.sessionsRemaining > 0);

  const [createAppointment, { isLoading: isCreating, error: createError }] = useCreateAppointmentMutation();
  const [requestCatalogDesign, { isLoading: isRequestingCatalog, error: requestCatalogError }] = useRequestCatalogDesignMutation();
  const isLoading = isCreating || isRequestingCatalog;

  const [booked,      setBooked]      = useState<AppointmentResponse | null>(null);
  const [depositDone, setDepositDone] = useState<"paid" | "cash" | "skipped" | null>(null);
  const [artistSearch, setArtistSearch] = useState("");
  const [packagePurchaseId, setPackagePurchaseId] = useState<string | null>(null);
  const [promoCodeNotRecognized, setPromoCodeNotRecognized] = useState(false);

  // Area photo + reference images — uploaded to R2 as they're picked (same presign→PUT flow as
  // Design revisions), before the appointment itself exists, so objects live under a
  // per-form-session key rather than an appointment id. Both optional here (unlike the guest
  // form, which requires both — Decision #6/Part 6d note: not flipping this existing form's
  // established optional-images expectation without an explicit go-ahead).
  const [uploadSessionId] = useState(() => generateUuid());
  const { upload: uploadImage } = usePresignedUpload();

  function buildUpload(category: AppointmentAttachmentCategory) {
    return async (file: File) => {
      const ext = ACCEPTED_IMAGE_TYPES[file.type];
      const objectKey = `appointments/pending/${uploadSessionId}/${category}/${Date.now()}-${generateUuid()}.${ext}`;
      return uploadImage(file, objectKey);
    };
  }

  const areaPhotos = useCategorizedImageUpload({
    maxImages: MAX_REFERENCE_IMAGES,
    upload:    buildUpload(AppointmentAttachmentCategory.AreaPhoto),
  });
  const referenceImages = useCategorizedImageUpload({
    maxImages: MAX_REFERENCE_IMAGES,
    upload:    buildUpload(AppointmentAttachmentCategory.Reference),
  });

  const anyImageUploading = areaPhotos.uploading || referenceImages.uploading;

  // Booking-content intake fields — kept outside react-hook-form, same pattern the pre-existing
  // image state already used, since these were added on top of an already-shipped schema.
  const [intake, setIntake] = useState<TattooIntakeValues>({
    tattooDescription: "", style: "", referralSource: "", referralSourceOther: "", safetyNotes: "",
  });
  const [tattooDescriptionError, setTattooDescriptionError] = useState<string | null>(null);
  // C04: "Something else (choose a session length)" picked on purpose. A waitlist claim or a flash design
  // already carries its own length, so those start there, as before.
  const [customLength, setCustomLength] = useState<boolean>(!!waitlistClaim || !!flashDesign);
  const [serviceChoiceError, setServiceChoiceError] = useState<string | null>(null);
  const [referralSourceOtherError, setReferralSourceOtherError] = useState<string | null>(null);
  const [desiredPlacement, setDesiredPlacement] = useState<string[]>([]);

  // Reward-bearing client referral (P1 #4) — distinct from the "how did you hear about
  // us" referralSource above. referralCode redeems someone else's code; applyOwnReward
  // spends the client's own earned credit (pre-checked when one exists).
  const [referralCode, setReferralCode] = useState("");
  const { data: myRewards } = useGetMyReferralRewardsQuery(undefined, { skip: !isClientRole });
  const unredeemedReward = myRewards?.find((r) => !r.isRedeemed) ?? null;
  const [applyOwnReward, setApplyOwnReward] = useState(true);

  const {
    register,
    control,
    handleSubmit,
    setValue,
    getValues,
    setError,
    formState: { errors, isDirty },
    reset: resetForm,
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    // S04: the error summary takes focus after a failed submit; the form library must not move it to a field after.
    shouldFocusError: false,
    defaultValues: {
      artistId:        "",
      bookAnyArtist:   false,
      durationMinutes: 60,
      clientId:        isClientRole ? (user?.id ?? "") : "",
      serviceId:       null,
      ...claimHandoffDefaults(waitlistClaim, VALID_DURATIONS),
    },
  });

  const watchedArtistId      = useWatch({ control, name: "artistId" });
  const watchedBookAnyArtist = useWatch({ control, name: "bookAnyArtist" });
  const watchedDate          = useWatch({ control, name: "scheduledAt" });
  const watchedDuration      = useWatch({ control, name: "durationMinutes" });
  const watchedServiceId     = useWatch({ control, name: "serviceId" });

  // A waitlist claim's offered slot, written on the studio's wall clock once the zone is known (and only
  // into an empty field, so it never overwrites a time the client has typed).
  const claimScheduledAt = claimHandoffScheduledAt(waitlistClaim, studioTz);
  useEffect(() => {
    if (claimScheduledAt && !getValues("scheduledAt")) setValue("scheduledAt", claimScheduledAt);
  }, [claimScheduledAt, getValues, setValue]);

  // Keep clientId current for client role
  useEffect(() => {
    if (isClientRole && myClient?.id) {
      setValue("clientId", myClient.id);
    }
  }, [isClientRole, myClient?.id, setValue]);

  // Dedup artists by id (safety net against any backend duplicate)
  const uniqueArtists = useMemo(() => {
    const seen = new Set<string>();
    return (artists ?? []).filter((a) => {
      if (seen.has(a.id)) return false;
      seen.add(a.id);
      return true;
    });
  }, [artists]);

  const filteredArtists = useMemo(() => {
    const term = artistSearch.toLowerCase().trim();
    if (!term) return uniqueArtists;
    return uniqueArtists.filter((a) =>
      `${a.firstName} ${a.lastName}`.toLowerCase().includes(term) ||
      a.specializations.some((s) => s.toLowerCase().includes(term)),
    );
  }, [uniqueArtists, artistSearch]);

  const selectedArtist = useMemo(
    () => uniqueArtists.find((a) => a.id === watchedArtistId) ?? null,
    [uniqueArtists, watchedArtistId],
  );

  const debouncedCheck = useDebouncedSlotCheckArgs(
    watchedArtistId, watchedBookAnyArtist, watchedDate, watchedDuration, studioTz,
  );

  const {
    data:       slotStatus,
    isFetching: checkingSlot,
  } = useCheckSlotAvailabilityQuery(debouncedCheck!, {
    skip: debouncedCheck === null,
  });

  // The slot list (C03): open times for the chosen artist (or any artist) and duration, a week at a time on the
  // studio's calendar. A preview, not a reservation: picking one only fills the time field below, which stays as
  // the manual alternative, and the booking itself decides.
  const [rangeStartState, setRangeStart] = useState<WallDate | null>(null);
  const [takenIso, setTakenIso] = useState<string | null>(null);
  const slotToday = studioTz ? studioWallDate(new Date(), studioTz) : null;
  const rangeStart = rangeStartState ?? slotToday;
  // C04: a client with services to choose from picks one (or "something else") before any length is assumed, so
  // no open times are listed for a length nobody chose.
  const serviceUnchosen = isClientRole && !watchedServiceId && !customLength
    && (services ?? []).some((svc) => svc.isActive);
  const canListSlots = studioReady && rangeStart !== null && watchedDuration > 0 && !serviceUnchosen
    && (watchedBookAnyArtist || !!watchedArtistId);
  const pickedIso = watchedDate ? studioWallInstant(watchedDate, studioTz)?.toISOString() ?? null : null;

  function pickSlot(iso: string) {
    if (!studioTz) return;
    setValue("scheduledAt", toStudioInputValue(new Date(iso), studioTz), { shouldValidate: true, shouldDirty: true });
  }

  const activeRules = depositRules?.filter((r) => r.isActive) ?? [];
  // The rule the server will apply: CreateAppointmentCommand takes the most recently updated
  // active rule (single-active is enforced; the ordering only matters for legacy data).
  const appliedRule = activeRules.reduce<DepositRuleResponse | null>(
    (latest, rule) => (latest === null || rule.updatedAt > latest.updatedAt ? rule : latest), null);
  const activeServices = useMemo(() => (services ?? []).filter((s) => s.isActive), [services]);
  const selectedService = useMemo(
    () => activeServices.find((s) => s.id === watchedServiceId) ?? null,
    [activeServices, watchedServiceId],
  );

  // A picked service's own duration is authoritative — locking it here matches what
  // CreateAppointmentCommand does server-side (it overwrites DurationMinutes from the
  // service, never trusting the request's value once a service is selected).
  useEffect(() => {
    if (selectedService) {
      setValue("durationMinutes", selectedService.durationMinutes);
    }
  }, [selectedService, setValue]);

  // C02: the review states what the sections above hold, in the words the sections use.
  const sections = useBookingSections("book-review");
  const { data: myStudio } = useGetMyStudioQuery();
  const watchedPromoCode = useWatch({ control, name: "promoCode" });
  const watchedNotes     = useWatch({ control, name: "notes" });
  const watchedClientId  = useWatch({ control, name: "clientId" });
  const creditApplied = isClientRole && applyOwnReward && !!unredeemedReward;
  const depositEstimate = estimateDeposit({
    packageCovered:  !!packagePurchaseId,
    serviceDeposit:  selectedService?.depositAmount ?? null,
    rule:            appliedRule,
    artistChosen:    !watchedBookAnyArtist && !!selectedArtist,
    studioAssigns:   watchedBookAnyArtist,
    hourlyRate:      selectedArtist?.hourlyRate ?? null,
    durationMinutes: watchedDuration,
  });
  // The 50-day card-deposit rule (2 Dec 2026) limits a client's own booking that asks for a deposit; the server decides
  // whether it applies (the studio takes card) and cuts the list. "awaiting-artist": a percent rule whose artist the
  // studio assigns, so the amount isn't known yet; asking for the cut is the side that never offers a refused time.
  const cardDepositExpected = isClientRole
    && (depositEstimate.kind === "amount" || depositEstimate.kind === "awaiting-artist");
  const slotsQuery = useGetAvailableSlotsQuery(
    canListSlots && rangeStart
      ? {
          artistId: watchedBookAnyArtist ? undefined : (watchedArtistId ?? undefined),
          ...slotRange(rangeStart),
          durationMinutes: watchedDuration,
          ...(cardDepositExpected ? { cardDepositExpected: true } : {}),
        }
      : skipToken,
  );
  const latestStart = canListSlots ? (slotsQuery.data?.latestStart ?? null) : null;
  const reviewGroups = buildReviewGroups();

  function buildReviewGroups(): ReviewGroup[] {
    const studioName = targetStudio?.name ?? myStudio?.name;
    const session: ReviewGroup = { section: "book-session", title: "Session", rows: [
      { label: "Studio", value: studioName ? `${studioName}${studioTz ? ` · ${studioTz}` : ""}` : "…" },
      { label: "Artist", value: watchedBookAnyArtist
        ? "The studio assigns one"
        : selectedArtist ? `${selectedArtist.firstName} ${selectedArtist.lastName}` : "Not chosen yet" },
    ] };
    if (isStaffRole) {
      const client = clients?.find((c) => c.id === watchedClientId);
      session.rows.push({ label: "Client", value: client ? `${client.firstName} ${client.lastName}` : "Not chosen yet" });
    }
    if (activeServices.length > 0) {
      session.rows.push({ label: "Service", value: selectedService?.name ?? (customLength ? "Something else" : "Not chosen yet") });
    }
    session.rows.push(
      { label: "Session length", value: serviceUnchosen
        ? "Set by the service you choose"
        : describeSessionLength(watchedDuration, selectedService?.name ?? null) },
      { label: "Date and time", value: pickedIso
        ? `${formatStudioTime(pickedIso, REVIEW_TIME_FORMAT, zone)}${studioTz ? ` (studio time, ${studioTz})` : ""}`
        : "Not chosen yet" },
    );
    const pkg = usablePackages.find((p) => p.id === packagePurchaseId);
    if (pkg) session.rows.push({ label: "Package", value: pkg.packageName ?? "Package" });
    const codes = [
      watchedPromoCode ? `Promo code ${watchedPromoCode}` : null,
      referralCode.trim() ? `Referral code ${referralCode.trim()}` : null,
      creditApplied ? "Your referral credit" : null,
    ].filter((c): c is string => c !== null);
    if (codes.length > 0) session.rows.push({ label: "Codes", value: codes.join(" · ") });

    const imageCount = (n: number, one: string, many: string) => (n === 0 ? null : `${n} ${n === 1 ? one : many}`);
    const images = [
      imageCount(areaPhotos.images.length, "photo of the area", "photos of the area"),
      imageCount(referenceImages.images.length, "reference image", "reference images"),
    ].filter((c): c is string => c !== null);
    const idea: ReviewGroup = { section: "book-idea", title: "Idea and photos", rows: [
      { label: "Your idea", value: intake.tattooDescription.trim() ? clip(intake.tattooDescription.trim()) : "Not written yet" },
      { label: "Where", value: bodyZonesInWords(desiredPlacement) || "None chosen" },
      { label: "Photos", value: images.length > 0 ? images.join(", ") : "None added" },
    ] };
    if (watchedNotes?.trim()) idea.rows.push({ label: "Notes", value: clip(watchedNotes.trim()) });
    return [session, idea];
  }

  // S04: one list of everything to fix, and a deliberate choice before leaving with entered details.
  const [attempt, setAttempt] = useState(0);
  const errorItems: FormErrorItem[] = [
    ...rhfErrorItems(errors, [
      { name: "artistId", label: "Artist" },
      { name: "clientId", label: "Client" },
      { name: "scheduledAt", label: "Date and time" },
      { name: "durationMinutes", label: "Session length" },
      { name: "promoCode", label: "Promo code" },
    ]),
    ...extraErrorItem("serviceId", "Service", serviceChoiceError),
    ...extraErrorItem("tattooDescription", "What would you like done?", tattooDescriptionError),
    ...extraErrorItem("referralSourceOther", "How did you hear about the studio?", referralSourceOtherError),
  ];
  // safetyNotes counts here on purpose, although a saved draft never keeps it (S04): someone whose only entry is
  // that answer still gets the leave-the-page warning, because leaving loses it and the draft can't bring it back.
  // Don't "fix" this to match the draft.
  const hasEntered = isDirty || intake.tattooDescription !== "" || intake.style !== "" || intake.referralSource !== ""
    || intake.safetyNotes !== "" || desiredPlacement.length > 0 || referralCode !== ""
    || areaPhotos.images.length > 0 || referenceImages.images.length > 0;

  // ── Saved booking draft (S04) ───────────────────────────────────────────────────────────────────────────────
  // A signed-in client's plain booking only: a waitlist claim or a flash design opens this form with its own
  // prefilled context, which a draft must not overwrite. Everything is kept except the safety notes.
  const draftsEnabled = isClientRole && !waitlistClaim && !flashDesign;
  // After the active studio is settled (?studio=<slug>), like the client lookup: a draft belongs to one studio.
  const draftQuery = useGetMyBookingDraftQuery(undefined, { skip: !draftsEnabled || !studioReady });
  const [saveDraft] = useSaveMyBookingDraftMutation();
  const [deleteDraft, { isLoading: discardingDraft }] = useDeleteMyBookingDraftMutation();
  // "pending" until the person chooses, when a draft exists. Nothing is saved over an existing draft before then.
  const [draftChoice, setDraftChoice] = useState<"pending" | "resumed" | "discarded">("pending");
  const allValues = useWatch({ control });
  const draftBody = draftPayload(
    {
      artistId:        allValues.artistId ?? null,
      bookAnyArtist:   allValues.bookAnyArtist ?? false,
      scheduledAt:     allValues.scheduledAt ?? "",
      durationMinutes: allValues.durationMinutes ?? 60,
      serviceId:       allValues.serviceId ?? null,
      promoCode:       allValues.promoCode ?? "",
      notes:           allValues.notes ?? "",
    },
    intake,
    desiredPlacement,
    referralCode,
  );
  const draftImages: BookingDraftImage[] = [
    ...areaPhotos.doneUrls().map((url) => ({ url, category: "AreaPhoto" as const })),
    ...referenceImages.doneUrls().map((url) => ({ url, category: "Reference" as const })),
  ];
  const draftImagesKey = JSON.stringify(draftImages);
  const existingDraft: BookingDraftResponse | null = draftQuery.data ?? null;
  const autosaveOn = draftsEnabled && draftQuery.isSuccess && !booked && hasEntered
    && (existingDraft === null || draftChoice !== "pending");

  // Approved useEffect: a debounced write-behind of what the person has typed. It sends; it never fetches.
  useEffect(() => {
    if (!autosaveOn) return;
    const id = setTimeout(() => {
      void saveDraft({ payload: draftBody, images: JSON.parse(draftImagesKey) as BookingDraftImage[] });
    }, 1500);
    return () => clearTimeout(id);
  }, [autosaveOn, draftBody, draftImagesKey, saveDraft]);

  function resumeDraft() {
    if (!existingDraft) return;
    const content = readDraft(existingDraft.payload);
    setDraftChoice("resumed");
    if (!content) return;
    resetForm({ ...content.form, clientId: myClient?.id ?? user?.id ?? "" });
    setIntake({ ...content.intake, safetyNotes: "" });
    setDesiredPlacement(content.desiredPlacement);
    setReferralCode(content.referralCode);
    areaPhotos.seed(existingDraft.images.filter((i) => i.category === "AreaPhoto"));
    referenceImages.seed(existingDraft.images.filter((i) => i.category === "Reference"));
  }

  function discardDraft() {
    setDraftChoice("discarded");
    void deleteDraft();
  }

  // S11: the artist and service the booking link chose. Only once the session is on the linked studio: before that the
  // lists can still be the last studio's.
  useApplyBookingLink({
    link:              readBookingLinkChoice(searchParams),
    enabled:           studioReady && !waitlistClaim && draftChoice !== "resumed",
    publicArtists:     targetStudio?.artists,
    offeredArtistIds:  uniqueArtists.map((a) => a.id),
    offeredServiceIds: activeServices.map((s) => s.id),
    chooseArtist:  (id) => { if (!getValues("artistId") && !getValues("bookAnyArtist")) setValue("artistId", id); },
    chooseService: (id) => { if (!getValues("serviceId") && !customLength) setValue("serviceId", id); },
  });
  // After the link: a list with one artist leaves nothing to ask.
  const artistSettled = useOnlyArtist({
    offeredArtistIds: studioReady && artists ? uniqueArtists.map((a) => a.id) : undefined,
    artistId:         watchedArtistId,
    bookAnyArtist:    watchedBookAnyArtist,
    chooseArtist:     (id) => setValue("artistId", id),
  });

  // When the draft was saved is a record, so it is shown in the reader's own zone (the rule in formatInStudioTimezone.ts).
  const draftNotice: DraftNoticeState | null = !draftsEnabled || booked
    ? null
    : draftQuery.isLoading
      ? { kind: "loading" }
      : draftQuery.isError
        ? { kind: "error", onRetry: () => void draftQuery.refetch() }
        : existingDraft && draftChoice === "pending"
          ? {
              kind: "offer",
              savedAtLabel: new Date(existingDraft.savedAt).toLocaleString("en-GB", { day: "numeric", month: "long", hour: "2-digit", minute: "2-digit" }),
              onResume: resumeDraft,
              onDiscard: discardDraft,
              busy: discardingDraft,
            }
          : null;

  // The checks kept outside the form library; run on every submit attempt, including one the form library already
  // refused, so the error summary lists everything at once (S04).
  function validateExtras(): boolean {
    const { tattooDescriptionError, referralSourceOtherError } = validateTattooIntake(intake);
    setTattooDescriptionError(tattooDescriptionError);
    setReferralSourceOtherError(referralSourceOtherError);
    const serviceError = serviceUnchosen ? "Choose a service, or \"Something else\" to choose a session length yourself." : null;
    setServiceChoiceError(serviceError);
    return !tattooDescriptionError && !referralSourceOtherError && !serviceError;
  }

  async function onSubmit(values: FormValues) {
    if (!validateExtras()) return;

    const at = checkStudioTime(values.scheduledAt, zone);
    if (!at.ok) {
      setError("scheduledAt", { message: studioTimeProblem(at.reason, "Appointment must be in the future") });
      return;
    }
    if (latestStart && isAfterLatestStart(at.instant, latestStart)) {
      setError("scheduledAt", { message: slotLimitNote(latestStart, "booking", zone) });
      return;
    }

    const clientId = isClientRole ? (myClient?.id ?? values.clientId) : values.clientId;
    const images = [
      ...areaPhotos.doneUrls().map((url) => ({ url, category: AppointmentAttachmentCategory.AreaPhoto })),
      ...referenceImages.doneUrls().map((url) => ({ url, category: AppointmentAttachmentCategory.Reference })),
    ];
    const body = {
      artistId:        values.bookAnyArtist ? null : values.artistId,
      clientId,
      date:            at.instant.toISOString(),
      durationMinutes: values.durationMinutes,
      serviceId:       values.serviceId ?? null,
      // The server always applies the studio's active DepositRule itself (single-active), so
      // there is nothing to choose here; the field stays in the request contract as null.
      depositRuleId:   null,
      promoCode:       values.promoCode || null,
      notes:           values.notes || null,
      tattooDescription:          intake.tattooDescription,
      style:                      intake.style || null,
      safetyNotes:                intake.safetyNotes || null,
      desiredPlacementLocations:  desiredPlacement,
      referralSource:             intake.referralSource || null,
      referralSourceOther:        intake.referralSourceOther || null,
      referralCode:               referralCode.trim() || null,
      referralRewardId:           (isClientRole && applyOwnReward && unredeemedReward) ? unredeemedReward.id : null,
      ...(images.length > 0 ? { images } : {}),
      packagePurchaseId,
      waitlistClaimToken: waitlistClaim?.token ?? null,
    };
    const result = flashDesign
      ? await requestCatalogDesign({ catalogDesignId: flashDesign.id, booking: body })
      : await createAppointment(body);
    if ("data" in result) {
      toast.success("Appointment requested.");
      // The request is sent, so its draft is done with (S04).
      if (draftsEnabled) { setDraftChoice("discarded"); void deleteDraft(); }
      setBooked(result.data ?? null);
      setPromoCodeNotRecognized(!!values.promoCode && !result.data?.promoCodeApplied);
      resetForm({
        artistId:        "",
        bookAnyArtist:   false,
        durationMinutes: 60,
        clientId:        isClientRole ? (myClient?.id ?? user?.id ?? "") : "",
        serviceId:       null,
        promoCode:       "",
      });
      setArtistSearch("");
      setPackagePurchaseId(null);
      // No explicit debouncedCheck reset needed — useDebouncedSlotCheckArgs derives it from the
      // same watched fields resetForm() above already clears, so it naturally settles to null.
      areaPhotos.clear();
      referenceImages.clear();
      setIntake({ tattooDescription: "", style: "", referralSource: "", referralSourceOther: "", safetyNotes: "" });
      setDesiredPlacement([]);
      setReferralCode("");
      setApplyOwnReward(true);
    } else if (isSlotTaken(result.error)) {
      // Someone else booked this time first (the server's post-lock check). Keep everything entered, never move
      // the appointment: say so, and offer the nearest open times from a fresh list for the person to choose.
      setTakenIso(at.instant.toISOString());
      setError("scheduledAt", { message: "That time was just booked. Choose another time." });
      if (canListSlots) void slotsQuery.refetch();
    } else if (cardDepositDateLimit(result.error)) {
      // The 50-day card-deposit rule, decided by the server: say where the limit is, on the time field.
      const limit = cardDepositDateLimit(result.error)!;
      setError("scheduledAt", { message: slotLimitNote(limit.latestStart, "booking", zone) });
    } else if (!isEmailNotConfirmed(result.error)) { // that one stands above the button (ConfirmEmailFirst)
      const errMsg =
        (result.error as { data?: { message?: string } } | undefined)?.data?.message
        ?? "Failed to book appointment.";
      toast.error(errMsg);
    }
  }

  function startOver() {
    setBooked(null);
    setDepositDone(null);
    setPromoCodeNotRecognized(false);
  }

  // Step 0 — resolving/switching to the studio linked from ?studio=<slug>
  if (studioSlug && studioLookupFailed) {
    return (
      <div
        role="alert"
        className="flex items-center gap-2 rounded-md border border-destructive/30
                   bg-destructive/5 px-3 py-3 text-sm text-destructive-text"
      >
        <AlertCircle className="h-4 w-4 shrink-0" aria-hidden="true" />
        This studio couldn&apos;t be found.
      </div>
    );
  }

  if (studioSlug && switchFailed) {
    return (
      <div
        role="alert"
        className="flex items-center gap-2 rounded-md border border-destructive/30
                   bg-destructive/5 px-3 py-3 text-sm text-destructive-text"
      >
        <AlertCircle className="h-4 w-4 shrink-0" aria-hidden="true" />
        {switchError ?? "Couldn't switch studios. Please try again."}
      </div>
    );
  }

  if (studioSlug && (resolvingStudioSlug || isSwitching || !switchAttempted)) {
    return (
      <div className="flex flex-col items-center justify-center gap-2 py-10
                       text-sm text-muted-foreground">
        <Loader2 className="h-5 w-5 animate-spin" aria-hidden="true" />
        Switching to this studio…
      </div>
    );
  }

  // A studio-less client (signed up with no studio, or hasn't booked anywhere yet)
  // landing here directly has no active tenant and nothing bookable — send them to
  // Discover instead of showing a broken, empty artist dropdown.
  if (isClientRole && !studioSlug && !tenantId) {
    return (
      <div className="flex flex-col items-center justify-center gap-3 py-10 text-center">
        <p className="text-sm text-muted-foreground">
          You haven&apos;t joined a studio yet. Browse studios to book your first appointment.
        </p>
        <Button asChild>
          <Link to="/discover">Browse studios</Link>
        </Button>
      </div>
    );
  }

  // Step 2 — deposit (clients only, when the appointment requires one)
  if (booked && isClientRole && booked.depositAmount > 0 && !depositDone) {
    return (
      <div className="space-y-4">
        <div className="text-center space-y-1">
          <p className="text-sm font-medium">Appointment requested!</p>
          <p className="text-xs text-muted-foreground">
            {bookingCurrency ? (
              <>
                Secure your slot with a deposit of{" "}
                <span className="font-medium text-foreground">
                  <Money amount={booked.depositAmount} currency={bookingCurrency} studio={bookingStudio} />
                </span>.
              </>
            ) : (
              "Secure your slot with a deposit."
            )}
          </p>
          {promoCodeNotRecognized && (
            <p className="text-[11px] text-muted-foreground">
              Promo code not recognized or expired — booked without a discount.
            </p>
          )}
        </div>

        <PaymentMethodSelector
          appointmentId={booked.id}
          amount={booked.depositAmount}
          countryCode={bookingStudio.countryCode}
          onSuccess={(method) => setDepositDone(method === "cash" ? "cash" : "paid")}
          onError={(message) => toast.error(message)}
        />

        <button
          type="button"
          onClick={() => setDepositDone("skipped")}
          className="w-full text-xs text-muted-foreground underline underline-offset-4 hover:text-foreground"
        >
          I&apos;ll sort the deposit out later
        </button>
      </div>
    );
  }

  // Step 3 — confirmation
  if (booked) {
    return (
      <div className="text-center space-y-3 py-6">
        {depositDone === "cash" ? (
          <Banknote aria-hidden="true" className="h-8 w-8 mx-auto text-green-500" />
        ) : (
          <CheckCircle2 aria-hidden="true" className="h-8 w-8 mx-auto text-green-500" />
        )}
        <p className="text-sm font-medium">Appointment requested!</p>
        <p className="text-xs text-muted-foreground">
          {depositDone === "paid"
            ? booked.artistId
              ? "Your deposit is paid — the artist will confirm soon."
              : "Your deposit is paid — the studio will assign an artist and confirm soon."
            : depositDone === "cash"
            ? booked.artistId
              ? "Bring the deposit in cash to the studio. The artist will confirm soon."
              : "Bring the deposit in cash to the studio. The studio will assign an artist and confirm soon."
            : depositDone === "skipped"
            ? booked.artistId
              ? "The studio will contact you about the deposit. The artist will confirm soon."
              : "The studio will contact you about the deposit and assign an artist soon."
            : booked.artistId
            ? "The artist will confirm soon."
            : "The studio will assign an artist and confirm soon."}
        </p>
        {promoCodeNotRecognized && (
          <p className="text-[11px] text-muted-foreground">
            Promo code not recognized or expired — booked without a discount.
          </p>
        )}
        <Button variant="outline" size="sm" onClick={startOver}>
          Book another
        </Button>
      </div>
    );
  }

  return (
    <form
      onSubmit={(e) => { setAttempt((n) => n + 1); void handleSubmit(onSubmit, () => { validateExtras(); })(e); }}
      className="space-y-5"
      noValidate
    >
      <UnsavedChangesGuard when={hasEntered && !isLoading} />
      <FormErrorSummary items={errorItems} attempt={attempt} />
      {/* text-muted-foreground/75 ≈ 4.7:1 on the dark theme's #09090b background — passes WCAG
          AA (measured 2026-09-05 while adding axe-core e2e coverage; /60 measured 3.38:1). */}
      <p className="text-xs text-muted-foreground">Fields marked * are needed.</p>

      {waitlistClaim && <WaitlistClaimNotice handoff={waitlistClaim} />}
      {draftNotice && <DraftRestoreNotice state={draftNotice} />}

      {flashDesign && <FlashDesignNotice design={flashDesign} />}

      <BookingSection
        id="book-session"
        number={1}
        title="Session"
        description={sessionDescription({ asksWho: isStaffRole || !artistSettled, hasServices: activeServices.length > 0 })}
        showBack={sections.changing === "book-session"}
        onBack={sections.backToReview}
      >
      {/* Let the studio choose. A studio with one artist asks neither this nor who: that artist is chosen (useOnlyArtist). */}
      {!artistSettled && (
        <div className="flex items-center justify-between rounded-md border border-border/40
                        bg-muted/20 px-3 py-2">
          <div>
            <p className="text-xs font-medium">Let the studio choose my artist</p>
            <p className="text-[11px] text-muted-foreground">
              We&apos;ll confirm someone&apos;s available — the studio assigns your artist before
              confirming.
            </p>
          </div>
          <Controller
            control={control}
            name="bookAnyArtist"
            render={({ field }) => (
              <ToggleSwitch
                checked={field.value}
                onChange={() => field.onChange(!field.value)}
                aria-label="Let the studio choose my artist"
              />
            )}
          />
        </div>
      )}

      {/* Artist selector */}
      {!artistSettled && !watchedBookAnyArtist && (
        <div className="space-y-1.5">
          <FieldLabel htmlFor="artistId" required>Artist</FieldLabel>
          <Controller
            control={control}
            name="artistId"
            render={({ field }) => (
              <Select
                disabled={loadingArtists}
                value={field.value ?? ""}
                onValueChange={field.onChange}
              >
                <SelectTrigger
                  id="artistId"
                  aria-label="Select artist"
                  className={cn(errors.artistId && "border-destructive-text")}
                >
                  {field.value && selectedArtist ? (
                    <span className="flex items-center gap-2">
                      <ArtistAvatar artist={selectedArtist} />
                      <span>{selectedArtist.firstName} {selectedArtist.lastName}</span>
                    </span>
                  ) : (
                    <SelectValue placeholder={loadingArtists ? "Loading artists…" : "Choose an artist"} />
                  )}
                </SelectTrigger>
                <SelectContent>
                  <div className="px-2 pb-1.5 pt-1">
                    <input
                      type="text"
                      placeholder="Search artists…"
                      value={artistSearch}
                      onChange={(e) => setArtistSearch(e.target.value)}
                      className="w-full rounded-sm border-0 bg-muted/50 px-2 py-1
                                 text-xs placeholder:text-muted-foreground
                                 focus:outline-hidden focus:ring-1 focus:ring-ring"
                      aria-label="Search artists"
                    />
                  </div>
                  {filteredArtists.length === 0 ? (
                    <div className="py-4 text-center text-xs text-muted-foreground">
                      {artists?.length === 0
                        ? "No artists configured for this studio."
                        : "No artists match your search."}
                    </div>
                  ) : (
                    filteredArtists.map((a) => (
                      <ArtistSelectItem key={a.id} artist={a} />
                    ))
                  )}
                </SelectContent>
              </Select>
            )}
          />
          {errors.artistId && (
            <p className="text-xs text-destructive-text" role="alert">
              {errors.artistId.message}
            </p>
          )}
        </div>
      )}

      {/* Client selector — visible for staff roles only */}
      {isStaffRole && (
        <div className="space-y-1.5">
          <FieldLabel htmlFor="clientId" required>Client</FieldLabel>
          <Controller
            control={control}
            name="clientId"
            render={({ field }) => (
              <Select
                disabled={loadingClients}
                value={field.value}
                onValueChange={field.onChange}
              >
                <SelectTrigger id="clientId" className={cn(errors.clientId && "border-destructive-text")}>
                  <SelectValue placeholder={loadingClients ? "Loading…" : "Select a client"} />
                </SelectTrigger>
                <SelectContent>
                  {clients?.map((c) => (
                    <SelectItem key={c.id} value={c.id}>
                      {c.firstName} {c.lastName}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            )}
          />
          {errors.clientId && (
            <p className="text-xs text-destructive-text" role="alert">
              {errors.clientId.message}
            </p>
          )}
        </div>
      )}

      {/* Service — picking one locks the session length (and, when the service has its own DepositAmount,
          replaces the Deposit rule step below) to what the studio configured for it; matches
          CreateAppointmentCommand's server-side override. C04: for a client it starts unchosen. */}
      {activeServices.length > 0 && (
        <ServiceChoiceSelect
          services={activeServices}
          choice={{ serviceId: watchedServiceId ?? null, custom: customLength }}
          requireChoice={isClientRole}
          error={serviceChoiceError}
          onChange={(choice) => {
            setValue("serviceId", choice.serviceId, { shouldDirty: true });
            setCustomLength(choice.custom);
            setServiceChoiceError(null);
          }}
        />
      )}

      {/* Open times (C03) — fills "Date and time" below, which stays for typing a time by hand */}
      <SlotPicker
        id="book-slots"
        zone={zone}
        today={slotToday}
        rangeStart={rangeStart}
        onRangeStart={setRangeStart}
        query={canListSlots ? slotsQuery : null}
        waitingFor={zone.status === "error"
          ? "Open times need the studio's time zone, which couldn't be loaded."
          : serviceUnchosen
            ? "Choose a service to see open times."
            : "Choose an artist, or let the studio choose, to see open times."}
        selectedIso={pickedIso}
        onPick={pickSlot}
        takenIso={takenIso !== null && takenIso === pickedIso ? takenIso : null}
      />

      {/* Date and time + session length */}
      <div className="grid grid-cols-2 gap-3">
        <div className="space-y-1.5 col-span-2 sm:col-span-1">
          <FieldLabel htmlFor="scheduledAt" required>Date and time</FieldLabel>
          <Input
            id="scheduledAt"
            type="datetime-local"
            min={studioTz ? toStudioInputValue(new Date(), studioTz) : undefined}
            aria-describedby="scheduledAt-hint scheduledAt-note"
            {...register("scheduledAt")}
            className={cn(errors.scheduledAt && "border-destructive-text")}
          />
          <p id="scheduledAt-hint" className="text-xs text-muted-foreground">{studioTimesHint(targetStudio?.city ?? myStudio?.city)}</p>
          <StudioDateTimeNote
            id="scheduledAt-note"
            zone={zone}
            value={watchedDate ?? ""}
            onRetry={studioSlug ? undefined : retrySessionZone}
          />
          {errors.scheduledAt && (
            <p className="text-xs text-destructive-text" role="alert">
              {errors.scheduledAt.message}
            </p>
          )}
        </div>

        <div className="space-y-1.5 col-span-2 sm:col-span-1">
          <FieldLabel htmlFor="durationMinutes" required={!selectedService && !serviceUnchosen}>Session length</FieldLabel>
          {/* C04: a consequence of the service, not a question; asked only for "something else". */}
          {selectedService ? (
            <div
              id="durationMinutes"
              className="flex min-h-9 items-center rounded-md border border-input bg-muted/40
                         px-3 py-1.5 text-sm text-muted-foreground"
            >
              {describeSessionLength(selectedService.durationMinutes, selectedService.name)}
            </div>
          ) : serviceUnchosen ? (
            <p id="durationMinutes" className="flex min-h-9 items-center text-sm text-muted-foreground">
              Set by the service you choose.
            </p>
          ) : (
            <Controller
              control={control}
              name="durationMinutes"
              render={({ field }) => (
                <Select
                  value={String(field.value)}
                  onValueChange={(v) => field.onChange(Number(v))}
                >
                  <SelectTrigger
                    id="durationMinutes"
                    className={cn(errors.durationMinutes && "border-destructive-text")}
                  >
                    <SelectValue placeholder="Select duration" />
                  </SelectTrigger>
                  <SelectContent>
                    {DURATION_OPTIONS.map(({ value, label }) => (
                      <SelectItem key={value} value={String(value)}>
                        {label}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              )}
            />
          )}
          {errors.durationMinutes && (
            <p className="text-xs text-destructive-text" role="alert">
              {errors.durationMinutes.message}
            </p>
          )}
        </div>
      </div>

      {/* Slot availability indicator */}
      {/* Always mounted: it holds the live region that announces the result (S06). */}
      <SlotAvailabilityIndicator
        checking={debouncedCheck !== null && checkingSlot}
        status={debouncedCheck !== null ? slotStatus : undefined}
        limitNote={latestStart && pickedIso && isAfterLatestStart(new Date(pickedIso), latestStart)
          ? slotLimitNote(latestStart, "booking", zone)
          : null}
      />

      {/* "Notify me" — offered once the requested slot comes back unavailable */}
      {debouncedCheck !== null && !checkingSlot && slotStatus?.available === false && (
        <NotifyMeDialog
          studioSlug={studioSlug}
          artistId={watchedBookAnyArtist ? null : (watchedArtistId || null)}
          preferredDate={watchedDate ? studioWallInstant(watchedDate, studioTz) : null}
          isAuthenticated
        />
      )}

      {/* Use a package — replaces the normal deposit step when selected; a package-covered
          booking is already paid for, so the backend zeroes the deposit and skips DepositRule
          entirely (see CreateAppointmentCommand.cs). */}
      {isClientRole && usablePackages.length > 0 && (
        <div className="space-y-1.5">
          <FieldLabel htmlFor="packagePurchaseId">Use a package</FieldLabel>
          <Select
            value={packagePurchaseId ?? "none"}
            onValueChange={(v) => setPackagePurchaseId(v === "none" ? null : v)}
          >
            <SelectTrigger id="packagePurchaseId">
              <SelectValue placeholder="Pay a deposit instead" />
            </SelectTrigger>
            <SelectContent>
              <SelectItem value="none">Pay a deposit instead</SelectItem>
              {usablePackages.map((p) => (
                <SelectItem key={p.id} value={p.id}>
                  {p.packageName ?? "Package"} — {p.sessionsRemaining} session{p.sessionsRemaining !== 1 ? "s" : ""} left
                </SelectItem>
              ))}
            </SelectContent>
          </Select>
          {packagePurchaseId && (
            <p className="text-xs text-muted-foreground">
              This booking will use 1 session from your package — no deposit needed.
            </p>
          )}
        </div>
      )}

      {isClientRole && unredeemedReward && (
        <div className="flex items-center justify-between gap-3 rounded-lg border border-dashed p-3">
          <div className="space-y-0.5">
            <p className="text-sm font-medium">Apply your referral credit</p>
            <p className="text-xs text-muted-foreground">
              {unredeemedReward.rewardPercent}% off this booking's deposit.
            </p>
          </div>
          <ToggleSwitch
            checked={applyOwnReward}
            onChange={() => setApplyOwnReward((v) => !v)}
            aria-label="Apply your referral credit"
          />
        </div>
      )}

      {/* C02: optional promotion and referral fields behind a disclosure. Kept as separately labelled fields
          ("Promo code", "Referral code") rather than one ambiguous "discount code", since a booking can carry
          both. */}
      {/* key: a resumed draft remounts it, so a restored code opens the disclosure (defaultOpen is read at mount). */}
      <OptionalCodes key={draftChoice} defaultOpen={!!watchedPromoCode || referralCode !== ""}>
        <div className="space-y-1.5">
          <FieldLabel htmlFor="promoCode">Promo code</FieldLabel>
          <Input
            id="promoCode"
            placeholder="Optional"
            autoCapitalize="characters"
            {...register("promoCode")}
          />
        </div>
        <div className="space-y-1.5">
          <FieldLabel htmlFor="referralCode">Referral code (optional)</FieldLabel>
          <Input
            id="referralCode"
            placeholder="e.g. ABC12345"
            value={referralCode}
            onChange={(e) => setReferralCode(e.target.value.toUpperCase())}
          />
        </div>
      </OptionalCodes>
      </BookingSection>

      <BookingSection
        id="book-idea"
        number={2}
        title="Idea and photos"
        description="What you'd like, where, and photos that show it."
        showBack={sections.changing === "book-idea"}
        onBack={sections.backToReview}
      >
      {/* Tattoo description, referral source, safety notes — shared with guest checkout */}
      <TattooIntakeFields
        value={intake}
        onChange={setIntake}
        tattooDescriptionError={tattooDescriptionError ?? undefined}
        referralSourceOtherError={referralSourceOtherError ?? undefined}
      />

      {/* Desired placement */}
      <DesiredPlacementField locations={desiredPlacement} onChange={setDesiredPlacement} />

      {/* Notes */}
      <div className="space-y-1.5">
        <FieldLabel htmlFor="notes">Notes</FieldLabel>
        <Textarea
          id="notes"
          rows={2}
          placeholder="Anything else for the studio?"
          aria-describedby="notes-hint"
          {...register("notes")}
          className="resize-none"
        />
        {/* A note goes into the studio's and the artist's emails, so health details belong in the intake's
            "Anything your artist should know?" above (never saved in a draft, never emailed). */}
        <p id="notes-hint" className="text-xs text-muted-foreground">
          Health details (conditions, allergies, medications) go in “Anything your artist should know?” above. Notes are
          emailed to the studio and your artist.
        </p>
      </div>

      {/* Area photo + reference images */}
      <CategorizedImagesField
        category={AppointmentAttachmentCategory.AreaPhoto}
        label="Photo of the area"
        purpose="So your artist can see the skin, the size and the placement before your session."
        helperText={`JPEG, PNG or WebP, ${UPLOAD_SIZE_HINT}, up to ${MAX_REFERENCE_IMAGES}`}
        required={false}
        max={MAX_REFERENCE_IMAGES}
        images={areaPhotos.images}
        error={areaPhotos.error}
        onPick={(files) => void areaPhotos.pick(files)}
        onRetry={(id) => void areaPhotos.retry(id)}
        onRemove={areaPhotos.remove}
        disabled={isLoading}
      />
      <CategorizedImagesField
        category={AppointmentAttachmentCategory.Reference}
        label="Reference images"
        purpose="The style or idea you have in mind, so your artist can plan the design."
        helperText={`JPEG, PNG or WebP, ${UPLOAD_SIZE_HINT}, up to ${MAX_REFERENCE_IMAGES}`}
        required={false}
        max={MAX_REFERENCE_IMAGES}
        images={referenceImages.images}
        error={referenceImages.error}
        onPick={(files) => void referenceImages.pick(files)}
        onRetry={(id) => void referenceImages.retry(id)}
        onRemove={referenceImages.remove}
        disabled={isLoading}
      />
      </BookingSection>

      {/* C02: the review. The deposit here is the old read-only estimate (C-11, 28 Oct: never a picker, since the
          server applies the studio's rule itself), now stated once and always called an estimate. */}
      <BookingReview
        id="book-review"
        number={3}
        groups={reviewGroups}
        onChange={sections.change}
        deposit={
          <DepositReviewValue
            estimate={depositEstimate}
            currency={bookingCurrency}
            studio={bookingStudio}
            discountPending={!!watchedPromoCode || referralCode.trim() !== "" || creditApplied}
            staff={isStaffRole}
          />
        }
        request={watchedBookAnyArtist
          ? "This is a request, not a confirmed appointment. The studio picks an artist and replies by email."
          : "This is a request, not a confirmed appointment. The studio replies by email."}
      >
      <ConfirmEmailFirst error={createError ?? requestCatalogError} />
      <Button
        type="submit"
        className="w-full font-medium"
        disabled={isLoading || slotStatus?.available === false || anyImageUploading}
      >
        {isLoading ? (
          <><Loader2 className="h-4 w-4 animate-spin mr-2" aria-hidden="true" />Sending…</>
        ) : anyImageUploading ? (
          <><Loader2 className="h-4 w-4 animate-spin mr-2" aria-hidden="true" />Uploading images…</>
        ) : (
          "Send request"
        )}
      </Button>

      <p className="text-center text-[11px] text-muted-foreground">
        The studio replies within 24 hours.
      </p>
      </BookingReview>
    </form>
  );
}
