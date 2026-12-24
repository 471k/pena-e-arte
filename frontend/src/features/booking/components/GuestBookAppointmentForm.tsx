import { useEffect, useMemo, useState } from "react";
import { useForm, Controller, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { AlertCircle, Loader2 } from "lucide-react";
import { Button }   from "@/shared/components/ui/button";
import { Input }    from "@/shared/components/ui/input";
import { ToggleSwitch } from "@/shared/components/ui/toggle-switch";
import { PhoneInput } from "@/shared/components/ui/phone-input";
import { asPhoneCountry } from "@/shared/utils/phoneCountries";
import { isValidE164Phone, PHONE_ERROR_MESSAGE } from "@/shared/utils/phoneValidation";
import {
  Select, SelectContent, SelectItem, SelectTrigger, SelectValue,
} from "@/shared/components/ui/select";
import { cn } from "@/shared/utils/cn";
import type { MoneyStudio } from "@/shared/hooks/useEurAllRate";
import {
  checkStudioTime, studioTimeProblem, studioWallDate, studioWallInstant, studioZoneFrom, toStudioInputValue,
  type WallDate,
} from "@/shared/utils/studioDay";
import { skipToken } from "@reduxjs/toolkit/query";
import { SlotPicker } from "@/features/appointments/components/SlotPicker";
import {
  cardDepositDateLimit, isAfterLatestStart, isSlotTaken, slotLimitNote, slotRange,
} from "@/features/appointments/slotList";
import { FormErrorSummary, type FormErrorItem } from "@/shared/components/FormErrorSummary";
import { UnsavedChangesGuard } from "@/shared/components/UnsavedChangesGuard";
import { extraErrorItem, rhfErrorItems } from "@/shared/utils/formErrorItems";
import { StudioDateTimeNote } from "@/shared/components/StudioDateTimeNote";
import { useCategorizedImageUpload } from "@/shared/hooks/useCategorizedImageUpload";
import { UPLOAD_SIZE_HINT } from "@/shared/uploads/uploadLimits";
import { useDebouncedSlotCheckArgs } from "@/shared/hooks/useDebouncedSlotCheckArgs";
import {
  useGetPublicBookingArtistsQuery,
  useCheckPublicSlotAvailabilityQuery,
  useGetPublicAvailableSlotsQuery,
  useGetPublicDepositRuleQuery,
  useGetPublicServicesQuery,
  useGetPublicStudioQuery,
  useCreateGuestAppointmentMutation,
  usePresignGuestUploadMutation,
} from "../../public/publicApi";
import { useApplyBookingLink, type BookingLinkChoice } from "@/features/appointments/bookingLink";
import { FieldLabel } from "@/features/appointments/components/FieldLabel";
import { ServiceChoiceSelect } from "@/features/appointments/components/ServiceChoiceSelect";
import { describeSessionLength } from "@/features/appointments/sessionLength";
import { estimateDeposit } from "@/features/appointments/depositEstimate";
import {
  BookingReview, BookingSection, DepositReviewValue, OptionalCodes, type ReviewGroup,
} from "@/features/appointments/components/BookingSections";
import { useBookingSections } from "@/features/appointments/components/useBookingSections";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { bodyZonesInWords } from "@/features/clients/components/BodyMap";
import { FlashDesignNotice } from "@/features/appointments/components/FlashDesignNotice";
import type { FlashDesignHandoff } from "@/features/appointments/flashDesignHandoff";
import { sessionDescription, studioTimesHint, useOnlyArtist } from "@/features/appointments/onlyArtist";
import { ReferralSourceField, SafetyNotesField, TattooIdeaFields } from "@/features/appointments/components/TattooIntakeFields";
import { validateTattooIntake, type TattooIntakeValues } from "@/features/appointments/components/tattooIntakeValidation";
import { CategorizedImagesField } from "@/features/appointments/components/CategorizedImagesField";
import { DesiredPlacementField } from "@/features/appointments/components/DesiredPlacementField";
import { SlotAvailabilityIndicator } from "@/features/appointments/components/SlotAvailabilityIndicator";
import { AppointmentAttachmentCategory } from "@/features/appointments/appointment.types";
import { claimHandoffDefaults, claimHandoffScheduledAt, type WaitlistClaimHandoff } from "@/features/waitlist/waitlistClaim";
import { WaitlistClaimNotice } from "@/features/waitlist/components/WaitlistClaimNotice";
import { GuestBookingHeading, GuestBookingSent, HaveTheseReady } from "./GuestBookingIntro";
import { GUEST_COLUMNS } from "./guestBookingLayout";

const VALID_DURATIONS = [30, 45, 60, 90, 120, 180, 240, 300, 360, 480] as const;
// Mirrors GetPresignedGuestUploadUrlValidator's accepted content types. The size limit it also checks is
// UPLOAD_SIZE_HINT's (shared/uploads/uploadLimits.ts).
const MAX_IMAGES = 6;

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

const schema = z.object({
  firstName:       z.string().min(1, "First name is required"),
  lastName:        z.string().min(1, "Last name is required"),
  email:           z.string().min(1, "Email is required").email("Invalid email"),
  marketingOptIn:  z.boolean(),
  phone:           z.string().min(1, "Phone number is required").refine(isValidE164Phone, PHONE_ERROR_MESSAGE),
  artistId:        z.string().nullable(),
  bookAnyArtist:   z.boolean(),
  // Read on the studio's wall clock: onSubmit checks "exists" and "in the future" with checkStudioTime (S01).
  scheduledAt:     z.string().min(1, "Select date and time"),
  // A picked service overrides this with its own DurationMinutes (which need not be one of
  // VALID_DURATIONS) — the preset-duration rule below only applies when no service is picked,
  // matching server-side (CreateAppointmentCommand ignores this field once a service is set).
  durationMinutes: z.number().int().positive("Select a valid appointment duration"),
  serviceId: z.string().nullable().optional(),
  promoCode: z.string().optional(),
  notes: z.string().optional(),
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

// Builds the shared useCategorizedImageUpload hook's `upload` function against the anonymous
// guest presign endpoint (Decision #10: image-only content types, server-constructed key, no
// client-supplied prefix) instead of the authenticated files/presign one BookAppointmentForm
// uses. The queue/preview/status state itself is no longer duplicated — see
// shared/hooks/useCategorizedImageUpload.ts. Found via /code-review, 2026-09-01.
function useGuestPresignUpload() {
  const [presign] = usePresignGuestUploadMutation();

  return function buildUpload(slug: string, category: "area" | "reference") {
    return async (file: File) => {
      try {
        const result = await presign({ slug, contentType: file.type, category, sizeBytes: file.size }).unwrap();
        const putResp = await fetch(result.uploadUrl, {
          method:  "PUT",
          body:    file,
          headers: { "Content-Type": file.type },
        });
        return putResp.ok ? result.publicUrl : null;
      } catch {
        return null;
      }
    };
  };
}

// The review's date and time, on the studio's clock (formatStudioTime adds the zone; never the browser's).
const REVIEW_TIME_FORMAT: Intl.DateTimeFormatOptions = {
  weekday: "short", day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit",
};

// Long free text is shortened in the review; the section above holds the whole of it.
function clip(text: string, max = 160): string {
  return text.length > max ? `${text.slice(0, max - 1).trimEnd()}…` : text;
}

/** Both kinds of photo are needed here, so one of them alone still counts as missing. */
function photosInReview(area: number, reference: number): { value: string; missing?: boolean } {
  if (area + reference === 0) return { value: "None added yet", missing: true };
  const ofArea = area === 0 ? "no photo of the area yet" : area === 1 ? "1 photo of the area" : `${area} photos of the area`;
  const ofIdea = reference === 0 ? "no reference image yet" : reference === 1 ? "1 reference image" : `${reference} reference images`;
  return { value: `${ofArea}, ${ofIdea}`, missing: area === 0 || reference === 0 };
}

interface GuestBookAppointmentFormProps {
  slug: string;
  /** C09: set when the visit came from a waitlist claim page (BookPage reads it from router state). */
  waitlistClaim?: WaitlistClaimHandoff | null;
  /** The artist and service the booking link chose (S11). */
  link?: BookingLinkChoice;
  /** The flash design whose "Book this design" opened the page. It goes along in the request's words. */
  flashDesign?: FlashDesignHandoff | null;
}

const NO_LINK: BookingLinkChoice = { artistSlug: null, serviceId: null };

// Two fields side by side where both get at least 17.5rem, else under each other: a phone, or large text.
const PAIR = "grid grid-cols-[repeat(auto-fit,minmax(min(17.5rem,100%),1fr))] items-start gap-x-4 gap-y-6";
const ERROR = "text-destructive-text";
/** Where a session length stands that nobody is asked for: as high as the field it replaces. */
const LENGTH_TEXT = "flex min-h-12 items-center text-muted-foreground";

/** Unauthenticated booking form for a visitor with no account yet (Decision #1 — true guest
 *  checkout). Identity fields (name/email/phone/marketing opt-in) are guest-only; the booking-
 *  content fields below are shared with the authenticated BookAppointmentForm (Decision #8). It is the whole of the page
 *  under the back link (GuestBookPage): the line under the heading names the artist who is chosen here. */
export function GuestBookAppointmentForm({ slug, waitlistClaim = null, link = NO_LINK, flashDesign = null }: GuestBookAppointmentFormProps) {
  const { data: artists, isLoading: loadingArtists } = useGetPublicBookingArtistsQuery(slug);
  const { data: depositRule } = useGetPublicDepositRuleQuery(slug);
  const { data: services } = useGetPublicServicesQuery(slug);
  const { data: publicStudio, isError: publicStudioFailed } = useGetPublicStudioQuery(slug);
  // A guest has no session studio: the date & time is read on the booked studio's own zone (S01).
  const zone = studioZoneFrom(publicStudio?.timezone, publicStudioFailed);
  const studioTz = zone.status === "ready" ? zone.timeZone : null;
  const moneyStudio: MoneyStudio = { countryCode: publicStudio?.countryCode, currency: publicStudio?.currency };
  const [createGuestAppointment, { isLoading: submitting }] = useCreateGuestAppointmentMutation();

  const [booked, setBooked] = useState(false);
  const [submitError, setSubmitError] = useState<string | null>(null);

  const buildGuestUpload = useGuestPresignUpload();
  const areaPhotos = useCategorizedImageUpload({
    maxImages: MAX_IMAGES,
    upload:    buildGuestUpload(slug, "area"),
  });
  const referenceImages = useCategorizedImageUpload({
    maxImages: MAX_IMAGES,
    upload:    buildGuestUpload(slug, "reference"),
  });
  const anyImageUploading = areaPhotos.uploading || referenceImages.uploading;

  const openingDescription = flashDesign ? `Flash design: "${flashDesign.title}".` : "";
  const [intake, setIntake] = useState<TattooIntakeValues>({
    tattooDescription: openingDescription, style: "", referralSource: "", referralSourceOther: "", safetyNotes: "",
  });
  const [tattooDescriptionError, setTattooDescriptionError] = useState<string | null>(null);
  // C04: "Something else (choose a session length)" picked on purpose; a waitlist claim carries its own length.
  const [customLength, setCustomLength] = useState<boolean>(!!waitlistClaim);
  const [serviceChoiceError, setServiceChoiceError] = useState<string | null>(null);
  const [referralSourceOtherError, setReferralSourceOtherError] = useState<string | null>(null);
  const [desiredPlacement, setDesiredPlacement] = useState<string[]>([]);
  const [referralCode, setReferralCode] = useState("");
  const [areaPhotoError, setAreaPhotoError] = useState<string | null>(null);
  const [referenceImageError, setReferenceImageError] = useState<string | null>(null);

  const {
    register, control, handleSubmit, setValue, getValues, setError,
    formState: { errors, isDirty },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    // S04: the error summary takes focus after a failed submit; the form library must not move it to a field after.
    shouldFocusError: false,
    defaultValues: {
      firstName: "", lastName: "", email: "", phone: "", marketingOptIn: false,
      artistId: "", bookAnyArtist: false, durationMinutes: 60, serviceId: null,
      ...claimHandoffDefaults(waitlistClaim, VALID_DURATIONS),
    },
  });

  const watchedArtistId      = useWatch({ control, name: "artistId" });
  const watchedBookAnyArtist = useWatch({ control, name: "bookAnyArtist" });
  const watchedDate          = useWatch({ control, name: "scheduledAt" });
  const watchedDuration      = useWatch({ control, name: "durationMinutes" });
  const watchedServiceId     = useWatch({ control, name: "serviceId" });

  // A waitlist claim's offered slot, on the studio's wall clock once the zone is known; never over a typed time.
  const claimScheduledAt = claimHandoffScheduledAt(waitlistClaim, studioTz);
  useEffect(() => {
    if (claimScheduledAt && !getValues("scheduledAt")) setValue("scheduledAt", claimScheduledAt);
  }, [claimScheduledAt, getValues, setValue]);

  useApplyBookingLink({
    link,
    enabled:           !waitlistClaim,
    publicArtists:     publicStudio?.artists,
    offeredArtistIds:  (artists ?? []).map((a) => a.artistId),
    offeredServiceIds: (services ?? []).map((s) => s.id),
    chooseArtist:  (id) => { if (!getValues("artistId") && !getValues("bookAnyArtist")) setValue("artistId", id); },
    chooseService: (id) => { if (!getValues("serviceId") && !customLength) setValue("serviceId", id); },
  });

  const artistSettled = useOnlyArtist({
    offeredArtistIds: artists?.map((a) => a.artistId),
    artistId:         watchedArtistId,
    bookAnyArtist:    watchedBookAnyArtist,
    chooseArtist:     (id) => setValue("artistId", id),
  });

  const selectedArtist = useMemo(
    () => (artists ?? []).find((a) => a.artistId === watchedArtistId) ?? null,
    [artists, watchedArtistId],
  );
  const selectedService = useMemo(
    () => (services ?? []).find((s) => s.id === watchedServiceId) ?? null,
    [services, watchedServiceId],
  );

  // A picked service's own duration is authoritative — locking it here matches what
  // CreateAppointmentCommand does server-side.
  useEffect(() => {
    if (selectedService) {
      setValue("durationMinutes", selectedService.durationMinutes);
    }
  }, [selectedService, setValue]);

  const debouncedCheck = useDebouncedSlotCheckArgs(
    watchedArtistId, watchedBookAnyArtist, watchedDate, watchedDuration, studioTz,
  );

  const { data: slotStatus, isFetching: checkingSlot } = useCheckPublicSlotAvailabilityQuery(
    debouncedCheck ? { slug, ...debouncedCheck } : { slug, date: "", durationMinutes: 0 },
    { skip: debouncedCheck === null },
  );

  // The slot list (C03), read from the public sibling endpoint. A preview, not a reservation: picking a time only
  // fills the field below, which stays for typing one by hand.
  const [rangeStartState, setRangeStart] = useState<WallDate | null>(null);
  const [takenIso, setTakenIso] = useState<string | null>(null);
  const slotToday = studioTz ? studioWallDate(new Date(), studioTz) : null;
  const rangeStart = rangeStartState ?? slotToday;
  // C04: with services to choose from, one is chosen (or "something else") before any length is assumed.
  const serviceUnchosen = !watchedServiceId && !customLength && (services ?? []).length > 0;
  const canListSlots = rangeStart !== null && watchedDuration > 0 && !serviceUnchosen
    && (watchedBookAnyArtist || !!watchedArtistId);
  const pickedIso = watchedDate ? studioWallInstant(watchedDate, studioTz)?.toISOString() ?? null : null;

  function pickSlot(iso: string) {
    if (!studioTz) return;
    setValue("scheduledAt", toStudioInputValue(new Date(iso), studioTz), { shouldValidate: true, shouldDirty: true });
  }

  // C02: the review states what the sections above hold, in the words the sections use.
  const sections = useBookingSections("guest-review");
  const [watchedFirst, watchedLast, watchedEmail, watchedPhone, watchedOptIn, watchedPromoCode, watchedNotes] =
    useWatch({ control, name: ["firstName", "lastName", "email", "phone", "marketingOptIn", "promoCode", "notes"] });
  const depositEstimate = estimateDeposit({
    packageCovered:  false,
    serviceDeposit:  selectedService?.depositAmount ?? null,
    rule:            depositRule ?? null,
    artistChosen:    !watchedBookAnyArtist && !!selectedArtist,
    studioAssigns:   watchedBookAnyArtist,
    hourlyRate:      selectedArtist?.hourlyRate ?? null,
    durationMinutes: watchedDuration,
  });
  // The 50-day card-deposit rule (2 Dec 2026), as on the signed-in form: a booking that asks for a deposit (or may, when
  // the studio assigns the artist under a percent rule) asks the server to cut the list where the rule applies.
  const cardDepositExpected = depositEstimate.kind === "amount" || depositEstimate.kind === "awaiting-artist";
  const slotsQuery = useGetPublicAvailableSlotsQuery(
    canListSlots && rangeStart
      ? {
          slug,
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
    const notChosen = { value: "Not chosen yet", missing: true };
    const session: ReviewGroup = { section: "guest-session", title: "Session", rows: [
      { label: "Studio", value: publicStudio ? `${publicStudio.name}${studioTz ? ` · ${studioTz}` : ""}` : "…" },
      { label: "Artist", ...(watchedBookAnyArtist ? { value: "The studio assigns one" } : selectedArtist ? { value: selectedArtist.name } : notChosen) },
    ] };
    if ((services ?? []).length > 0) {
      session.rows.push({ label: "Service", ...(selectedService ? { value: selectedService.name } : customLength ? { value: "Something else" } : notChosen) });
    }
    session.rows.push(
      { label: "Session length", value: serviceUnchosen
        ? "Set by the service you choose"
        : describeSessionLength(watchedDuration, selectedService?.name ?? null) },
      { label: "Date and time", ...(pickedIso
        ? { value: `${formatStudioTime(pickedIso, REVIEW_TIME_FORMAT, zone)}${studioTz ? ` (studio time, ${studioTz})` : ""}` }
        : notChosen) },
    );

    const idea: ReviewGroup = { section: "guest-idea", title: "Idea and photos", rows: [
      { label: "Your idea", ...(intake.tattooDescription.trim()
        ? { value: clip(intake.tattooDescription.trim()) }
        : { value: "Not written yet", missing: true }) },
      { label: "Where", value: bodyZonesInWords(desiredPlacement) || "None chosen" },
      { label: "Photos", ...photosInReview(areaPhotos.images.length, referenceImages.images.length) },
    ] };
    if (watchedNotes?.trim()) idea.rows.push({ label: "Notes", value: clip(watchedNotes.trim()) });

    const typed = (value: string | undefined) => (value?.trim() ? { value: value.trim() } : { value: "Not filled in yet", missing: true });
    const contact: ReviewGroup = { section: "guest-contact", title: "Contact", rows: [
      { label: "Name", ...typed([watchedFirst, watchedLast].map((v) => v?.trim()).filter(Boolean).join(" ")) },
      { label: "Email", ...typed(watchedEmail) },
      { label: "Phone", ...typed(watchedPhone) },
      { label: "News and updates", value: watchedOptIn ? "Yes, sign me up" : "No" },
    ] };
    const codes = [
      watchedPromoCode ? `Promo code ${watchedPromoCode}` : null,
      referralCode.trim() ? `Referral code ${referralCode.trim()}` : null,
    ].filter((c): c is string => c !== null);
    if (codes.length > 0) contact.rows.push({ label: "Codes", value: codes.join(" · ") });
    return [session, idea, contact];
  }

  // S04: one list of everything to fix, and a deliberate choice before leaving with entered details.
  const [attempt, setAttempt] = useState(0);
  const errorItems: FormErrorItem[] = [
    // In the order the sections show them (C02: session, idea and references, then contact).
    ...rhfErrorItems(errors, [{ name: "artistId", label: "Artist" }]),
    ...extraErrorItem("serviceId", "Service", serviceChoiceError),
    ...rhfErrorItems(errors, [
      { name: "scheduledAt", label: "Date and time" },
      { name: "durationMinutes", label: "Session length" },
    ]),
    ...extraErrorItem("tattooDescription", "What would you like done?", tattooDescriptionError),
    ...extraErrorItem(`images-${AppointmentAttachmentCategory.AreaPhoto}`, "Photo of the area", areaPhotoError),
    ...extraErrorItem(`images-${AppointmentAttachmentCategory.Reference}`, "Reference images", referenceImageError),
    ...extraErrorItem("referralSourceOther", "How did you hear about the studio?", referralSourceOtherError),
    ...rhfErrorItems(errors, [
      { name: "firstName", label: "First name" },
      { name: "lastName", label: "Last name" },
      { name: "email", label: "Email" },
      { name: "phone", label: "Phone" },
    ]),
  ];
  const hasEntered = isDirty || intake.tattooDescription !== openingDescription || intake.style !== "" || intake.referralSource !== ""
    || intake.safetyNotes !== "" || desiredPlacement.length > 0 || referralCode !== ""
    || areaPhotos.images.length > 0 || referenceImages.images.length > 0;

  // The checks kept outside the form library (description, referral "other", both images). Run on every submit
  // attempt, including one the form library already refused, so the error summary lists everything at once (S04).
  function validateExtras(): boolean {
    setAreaPhotoError(null);
    setReferenceImageError(null);
    const { tattooDescriptionError, referralSourceOtherError } = validateTattooIntake(intake);
    setTattooDescriptionError(tattooDescriptionError);
    setReferralSourceOtherError(referralSourceOtherError);
    let valid = !tattooDescriptionError && !referralSourceOtherError;
    if (areaPhotos.doneUrls().length === 0) {
      setAreaPhotoError("A photo of the area is required.");
      valid = false;
    }
    if (referenceImages.doneUrls().length === 0) {
      setReferenceImageError("At least one reference image is required.");
      valid = false;
    }
    const serviceError = serviceUnchosen ? "Choose a service, or \"Something else\" to choose a session length yourself." : null;
    setServiceChoiceError(serviceError);
    return valid && !serviceError;
  }

  async function onSubmit(values: FormValues) {
    setSubmitError(null);

    let valid = validateExtras();
    const at = checkStudioTime(values.scheduledAt, zone);
    if (!at.ok) {
      setError("scheduledAt", { message: studioTimeProblem(at.reason, "Appointment must be in the future") });
      valid = false;
    } else if (latestStart && isAfterLatestStart(at.instant, latestStart)) {
      setError("scheduledAt", { message: slotLimitNote(latestStart, "booking", zone) });
      valid = false;
    }
    if (!valid || !at.ok) return;

    const images = [
      ...areaPhotos.doneUrls().map((url) => ({ url, category: AppointmentAttachmentCategory.AreaPhoto })),
      ...referenceImages.doneUrls().map((url) => ({ url, category: AppointmentAttachmentCategory.Reference })),
    ];

    const result = await createGuestAppointment({
      slug,
      body: {
        firstName:      values.firstName,
        lastName:       values.lastName,
        email:          values.email,
        phone:          values.phone,
        marketingOptIn: values.marketingOptIn,
        booking: {
          artistId:        values.bookAnyArtist ? null : values.artistId,
          // Ignored by CreateGuestAppointmentHandler (it resolves the real client server-side) —
          // but the backend's ClientId is a non-nullable Guid, so this must still be one
          // syntactically valid GUID, not an empty string (which fails JSON→Guid deserialization
          // and 400s the whole request before the handler ever runs).
          clientId:        "00000000-0000-0000-0000-000000000000",
          date:            at.instant.toISOString(),
          durationMinutes: values.durationMinutes,
          serviceId:       values.serviceId ?? null,
          notes:           values.notes || null,
          tattooDescription:         intake.tattooDescription,
          style:                     intake.style || null,
          safetyNotes:               intake.safetyNotes || null,
          desiredPlacementLocations: desiredPlacement,
          referralSource:            intake.referralSource || null,
          referralSourceOther:       intake.referralSourceOther || null,
          referralCode:              referralCode.trim() || null,
          images,
          promoCode: values.promoCode || null,
          waitlistClaimToken: waitlistClaim?.token ?? null,
        },
      },
    });

    if ("data" in result) {
      // Backend intentionally responds identically here whether a new booking was created or
      // the email collided with an existing account (enumeration-resistance, 2026-09-01) — the
      // success screen's copy already covers both ("check your email"; an existing-account
      // guest gets a different email telling them to log in instead).
      setBooked(true);
    } else if (isSlotTaken(result.error)) {
      // Someone else booked this time first. Keep everything entered and never move the appointment: say so and
      // offer the nearest open times from a fresh list.
      setTakenIso(at.instant.toISOString());
      setError("scheduledAt", { message: "That time was just booked. Choose another time." });
      if (canListSlots) void slotsQuery.refetch();
    } else if (cardDepositDateLimit(result.error)) {
      const limit = cardDepositDateLimit(result.error)!;
      setError("scheduledAt", { message: slotLimitNote(limit.latestStart, "booking", zone) });
    } else {
      const errMsg = (result.error as { data?: { message?: string } } | undefined)?.data?.message;
      setSubmitError(errMsg ?? "Failed to book appointment. Please try again.");
    }
  }

  if (booked) {
    // Deliberately generic — the backend responds identically whether a new booking was
    // created or the email already had an account (enumeration-resistance, 2026-09-01), so this
    // screen can't claim "Appointment requested!" as a certainty. The follow-up email
    // disambiguates: a booking-confirmation + set-password email for a genuinely new guest, or
    // a "log in to book" notice if the email already had an account.
    return <GuestBookingSent />;
  }

  const at = publicStudio ? `${publicStudio.name}, ${publicStudio.city}` : null;
  const lead = at && `${!watchedBookAnyArtist && selectedArtist ? `With ${selectedArtist.name} at` : "At"} ${at}. Send a request, and the studio replies within 24 hours.`;

  return (
    <>
    <GuestBookingHeading lead={lead ?? undefined} />
    <div className={GUEST_COLUMNS}>
    {publicStudio && (
      <HaveTheseReady studio={publicStudio} className="page-lg:sticky page-lg:top-[5.5rem] page-lg:col-start-2 page-lg:row-start-1" />
    )}
    <form
      aria-label="Booking request"
      onSubmit={(e) => { setAttempt((n) => n + 1); void handleSubmit(onSubmit, () => { validateExtras(); })(e); }}
      className="min-w-0 space-y-5 page-lg:col-start-1 page-lg:row-start-1 page-lg:max-w-[47.5rem]"
      noValidate
    >
      <UnsavedChangesGuard when={hasEntered && !submitting} />
      <FormErrorSummary items={errorItems} attempt={attempt} />
      <p className="text-muted-foreground">Fields marked * are needed.</p>

      {waitlistClaim && <WaitlistClaimNotice handoff={waitlistClaim} />}
      {flashDesign && <FlashDesignNotice design={flashDesign} />}

      <BookingSection
        id="guest-session"
        number={1}
        title="Session"
        description={sessionDescription({ asksWho: !artistSettled, hasServices: (services ?? []).length > 0 })}
        showBack={sections.changing === "guest-session"}
        onBack={sections.backToReview}
      >
      {/* A studio with one artist asks nothing here: that artist is chosen (useOnlyArtist). */}
      {!artistSettled && !watchedBookAnyArtist && (
        <div className="space-y-1.5">
          <FieldLabel htmlFor="artistId" required>Artist</FieldLabel>
          <Controller
            control={control}
            name="artistId"
            render={({ field }) => (
              <Select disabled={loadingArtists} value={field.value ?? ""} onValueChange={field.onChange}>
                <SelectTrigger id="artistId" className={cn(errors.artistId && "border-destructive-text")}>
                  <SelectValue placeholder={loadingArtists ? "Loading artists…" : "Choose an artist"} />
                </SelectTrigger>
                <SelectContent touchItems>
                  {(artists ?? []).map((a) => (
                    <SelectItem key={a.artistId} value={a.artistId}>{a.name}</SelectItem>
                  ))}
                </SelectContent>
              </Select>
            )}
          />
          {errors.artistId && <p className={ERROR} role="alert">{errors.artistId.message}</p>}
        </div>
      )}

      {!artistSettled && (
        <div className="flex min-h-12 items-center justify-between gap-3 rounded-md border border-rule bg-card px-4 py-2">
          <p className="font-medium">Let the studio choose my artist</p>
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

      {/* Service — picking one locks the session length (and, when the service has its own DepositAmount, replaces
          the deposit estimate below) to what the studio configured; matches CreateAppointmentCommand's server-side
          override. C04: it starts unchosen, and "Something else" is the last option, not the default. */}
      {services && services.length > 0 && (
        <ServiceChoiceSelect
          services={services}
          choice={{ serviceId: watchedServiceId ?? null, custom: customLength }}
          requireChoice
          error={serviceChoiceError}
          touchItems
          onChange={(choice) => {
            setValue("serviceId", choice.serviceId, { shouldDirty: true });
            setCustomLength(choice.custom);
            setServiceChoiceError(null);
          }}
        />
      )}

      {/* Open times (C03) — fills "Date and time" below, which stays for typing a time by hand */}
      <SlotPicker
        id="guest-slots"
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

      {/* Date and length. The hint is long, so the two fields line up at the top, not at the bottom. */}
      <div className={PAIR}>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="scheduledAt" required>Date and time</FieldLabel>
          <Input
            id="scheduledAt"
            type="datetime-local"
            min={studioTz ? toStudioInputValue(new Date(), studioTz) : undefined}
            aria-describedby="scheduledAt-hint scheduledAt-note"
            {...register("scheduledAt")}
            className={cn(errors.scheduledAt && "border-destructive-text")}
          />
          <p id="scheduledAt-hint" className="text-muted-foreground">{studioTimesHint(publicStudio?.city)}</p>
          <StudioDateTimeNote id="scheduledAt-note" zone={zone} value={watchedDate ?? ""} />
          {errors.scheduledAt && <p className={ERROR} role="alert">{errors.scheduledAt.message}</p>}
        </div>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="durationMinutes" required={!selectedService && !serviceUnchosen}>Session length</FieldLabel>
          {/* C04: a consequence of the service, not a question; asked only for "something else". */}
          {selectedService ? (
            <div id="durationMinutes" className={cn(LENGTH_TEXT, "rounded-md border border-rule bg-card px-3 py-1.5")}>
              {describeSessionLength(selectedService.durationMinutes, selectedService.name)}
            </div>
          ) : serviceUnchosen ? (
            <p id="durationMinutes" className={LENGTH_TEXT}>Set by the service you choose.</p>
          ) : (
            <Controller
              control={control}
              name="durationMinutes"
              render={({ field }) => (
                <Select value={String(field.value)} onValueChange={(v) => field.onChange(Number(v))}>
                  <SelectTrigger id="durationMinutes" className={cn(errors.durationMinutes && "border-destructive-text")}>
                    <SelectValue placeholder="Select duration" />
                  </SelectTrigger>
                  <SelectContent touchItems>
                    {DURATION_OPTIONS.map(({ value, label }) => (
                      <SelectItem key={value} value={String(value)}>{label}</SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              )}
            />
          )}
          {errors.durationMinutes && <p className={ERROR} role="alert">{errors.durationMinutes.message}</p>}
        </div>
      </div>

      {/* Always mounted: it holds the live region that announces the result (S06). */}
      <SlotAvailabilityIndicator
        checking={debouncedCheck !== null && checkingSlot}
        status={debouncedCheck !== null ? slotStatus : undefined}
        limitNote={latestStart && pickedIso && isAfterLatestStart(new Date(pickedIso), latestStart)
          ? slotLimitNote(latestStart, "booking", zone)
          : null}
      />

      </BookingSection>

      <BookingSection
        id="guest-idea"
        number={2}
        title="Idea and photos"
        description="What you'd like, where, and photos that show it."
        showBack={sections.changing === "guest-idea"}
        onBack={sections.backToReview}
      >
      <TattooIdeaFields value={intake} onChange={setIntake} descriptionError={tattooDescriptionError ?? undefined} touchItems />

      <DesiredPlacementField locations={desiredPlacement} onChange={setDesiredPlacement} />

      {/* Both required for guest checkout (Decision #6) — unlike the existing authenticated
          form, which keeps both optional (Part 6d note). */}
      <div className={PAIR}>
        <CategorizedImagesField
          category={AppointmentAttachmentCategory.AreaPhoto}
          label="Photo of the area"
          purpose="So your artist can see the skin, the size and the placement before your session."
          helperText={`JPEG, PNG or WebP, ${UPLOAD_SIZE_HINT}, up to ${MAX_IMAGES}`}
          required
          max={MAX_IMAGES}
          images={areaPhotos.images}
          error={areaPhotos.error ?? areaPhotoError}
          onPick={(files) => void areaPhotos.pick(files)}
          onRetry={(id) => void areaPhotos.retry(id)}
          onRemove={areaPhotos.remove}
          disabled={submitting}
        />
        <CategorizedImagesField
          category={AppointmentAttachmentCategory.Reference}
          label="Reference images"
          purpose="The style or idea you have in mind, so your artist can plan the design."
          helperText={`JPEG, PNG or WebP, ${UPLOAD_SIZE_HINT}, up to ${MAX_IMAGES}`}
          required
          max={MAX_IMAGES}
          images={referenceImages.images}
          error={referenceImages.error ?? referenceImageError}
          onPick={(files) => void referenceImages.pick(files)}
          onRetry={(id) => void referenceImages.retry(id)}
          onRemove={referenceImages.remove}
          disabled={submitting}
        />
      </div>

      <SafetyNotesField value={intake} onChange={setIntake} />
      <ReferralSourceField value={intake} onChange={setIntake} otherError={referralSourceOtherError ?? undefined} touchItems />
      </BookingSection>

      <BookingSection
        id="guest-contact"
        number={3}
        title="Contact"
        description="How the studio reaches you about this request."
        showBack={sections.changing === "guest-contact"}
        onBack={sections.backToReview}
      >
      <div className={PAIR}>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="firstName" required>First name</FieldLabel>
          <Input id="firstName" autoComplete="given-name" {...register("firstName")}
                 className={cn(errors.firstName && "border-destructive-text")} />
          {errors.firstName && <p className={ERROR} role="alert">{errors.firstName.message}</p>}
        </div>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="lastName" required>Last name</FieldLabel>
          <Input id="lastName" autoComplete="family-name" {...register("lastName")}
                 className={cn(errors.lastName && "border-destructive-text")} />
          {errors.lastName && <p className={ERROR} role="alert">{errors.lastName.message}</p>}
        </div>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="email" required>Email</FieldLabel>
          <Input id="email" type="email" autoComplete="email" {...register("email")}
                 className={cn(errors.email && "border-destructive-text")} />
          {errors.email && <p className={ERROR} role="alert">{errors.email.message}</p>}
        </div>
        <div className="min-w-0 space-y-1.5">
          <FieldLabel htmlFor="phone" required>Phone</FieldLabel>
          <Controller
            control={control}
            name="phone"
            render={({ field }) => (
              <PhoneInput
                id="phone"
                autoComplete="tel-national"
                value={field.value}
                onChange={field.onChange}
                onBlur={field.onBlur}
                defaultCountry={asPhoneCountry(publicStudio?.countryCode)}
                aria-invalid={!!errors.phone}
                touchItems
              />
            )}
          />
          {errors.phone && <p className={ERROR} role="alert">{errors.phone.message}</p>}
        </div>
      </div>

      {/* Consent: off until the visitor ticks it. */}
      <label className="flex min-h-11 cursor-pointer items-center gap-3">
        <input type="checkbox" {...register("marketingOptIn")} className="h-5 w-5 shrink-0 accent-primary" />
        Sign up for news and updates
      </label>

      {/* C02: optional promotion and referral fields behind a disclosure; the referral code stays distinct from
          "how did you hear about us" in the idea section. */}
      <OptionalCodes defaultOpen={!!watchedPromoCode || referralCode !== ""}>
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
          <FieldLabel htmlFor="guestReferralCode">Referral code (optional)</FieldLabel>
          <Input
            id="guestReferralCode"
            placeholder="e.g. ABC12345"
            value={referralCode}
            onChange={(e) => setReferralCode(e.target.value.toUpperCase())}
            disabled={submitting}
          />
        </div>
      </OptionalCodes>
      </BookingSection>

      <BookingReview
        id="guest-review"
        number={4}
        groups={reviewGroups}
        onChange={sections.change}
        deposit={
          <DepositReviewValue
            estimate={depositEstimate}
            currency={publicStudio?.currency}
            studio={moneyStudio}
            discountPending={!!watchedPromoCode || referralCode.trim() !== ""}
          />
        }
        request={watchedBookAnyArtist
          ? "This is a request, not a confirmed appointment. The studio picks an artist and replies by email."
          : "This is a request, not a confirmed appointment. The studio replies by email."}
      >
      {/* A refusal from the server shows beside the button that sent the request, not at the top of the page. */}
      {submitError && (
        <div
          role="alert"
          className="flex items-center gap-2 rounded-md border border-destructive-text bg-destructive/5 px-4 py-3 text-destructive-text"
        >
          <AlertCircle className="h-4 w-4 shrink-0" aria-hidden="true" />
          {submitError}
        </div>
      )}
      <Button
        type="submit"
        className="h-12 w-full text-base font-semibold"
        disabled={submitting || slotStatus?.available === false || anyImageUploading}
      >
        {submitting ? (
          <><Loader2 className="h-4 w-4 animate-spin mr-2" aria-hidden="true" />Sending…</>
        ) : anyImageUploading ? (
          <><Loader2 className="h-4 w-4 animate-spin mr-2" aria-hidden="true" />Uploading images…</>
        ) : (
          "Send request"
        )}
      </Button>

      <p className="text-muted-foreground">
        No account needed. We&apos;ll set one up for you and email you a link to manage this booking.
      </p>
      </BookingReview>
    </form>
    </div>
    </>
  );
}
