import { createApi, fetchBaseQuery, type FetchBaseQueryMeta } from "@reduxjs/toolkit/query/react";
import type { RootState } from "@/app/store";
import type { FileConductReportArgs, ReportableAppointment } from "@/features/conduct-reports/conductReports.types";
import type { PresignUploadResponse } from "@/shared/api/filesApi";
import type { AvailableSlotsResponse, SlotAvailabilityResponse } from "@/features/appointments/appointment.types";
import { withReloadPrompt } from "@/features/app-version/reloadRequired";
import type { FeedSort } from "./discoverLocation";

export interface PublicArtistSummary {
  artistId:        string;
  name:            string;
  slug:            string;
  bio:             string | null;
  profileImageUrl: string | null;
  specializations: string[];
  averageRating:   number | null;
  reviewCount:     number;
  /** Up to 4 of the artist's newest photos. Missing while an older API still answers during a deploy. */
  previewImages?:  string[] | null;
}

export interface PublicSocialLinkResponse {
  platform:   string;
  handle:     string;
  isVerified: boolean;
  profileUrl: string;
}

export interface PublicStudioHoursResponse {
  dayOfWeek: number;
  startTime: string;
  endTime:   string;
  isOpen:    boolean;
}

export interface PublicStudioResponse {
  studioId:       string;
  name:           string;
  slug:           string;
  city:           string;
  latitude:       number;
  longitude:      number;
  description:    string | null;
  coverImageUrl:  string | null;
  phoneNumber:    string | null;
  averageRating:  number | null;
  reviewCount:    number;
  galleryImages:  string[];
  artists:        PublicArtistSummary[];
  showBookingCta: boolean;
  socialLinks:    PublicSocialLinkResponse[];
  hours:          PublicStudioHoursResponse[];
  timezone:       string;
  /**
   * Whether the website embed shows "Powered by TattooOS" (the studio's branding switch). Only this yes/no
   * is public, never the plan behind it. The studio and artist pages on tattooos.co never show the line.
   */
  showPlatformBranding: boolean;
  /** False when the owner took the studio off Discover: the page still opens, and asks search engines not to list it. */
  listedOnDiscover?: boolean;
  addressLine1:   string | null;
  addressLine2:   string | null;
  postalCode:     string | null;
  currency:       string;
  /** The studio's ISO country code — the guest booking phone field defaults to its dial prefix. */
  countryCode:    string;
  /** Missing (not null) while an older API still answers during a deploy; the same goes for `upcomingClosures`. */
  logoUrl?:       string | null;
  /** Whole days on the studio's own calendar, first and last included ("2026-12-24"). Never the reason. */
  upcomingClosures?: { startDate: string; endDate: string }[] | null;
}

export interface CountryDefaultCurrencyResponse {
  countryCode: string;
  currency:    string | null;
}

/** Where the visitor's IP resolves to; each field is null when it can't be resolved. Used only to
 * default form fields (country, timezone), never shown. */
export interface VisitorGeoResponse {
  countryCode: string | null;
  timeZone:    string | null;
}

export interface ArtistPortfolioImage {
  imageId:  string;
  imageUrl: string;
  style:    string | null;
  category: string | null;
}

export interface PublicArtistResponse {
  artistId:        string;
  name:            string;
  slug:            string;
  bio:             string | null;
  profileImageUrl: string | null;
  portfolioImages: ArtistPortfolioImage[];
  specializations: string[];
  hourlyRate:      number | null;
  averageRating:   number | null;
  reviewCount:     number;
  studioName:      string;
  studioSlug:      string;
  /** Both missing while an older API still answers during a deploy: no city is named and no open time asked for. */
  studioCity?:     string;
  studioTimezone?: string;
  /** Whether this artist can be booked at all: active, with at least one working day. */
  showBookingCta:  boolean;
  isOwnProfile:    boolean;
  socialLinks:     PublicSocialLinkResponse[];
  currency:        string;
  /** The studio's ISO country code (with currency: lek is shown next to euro for Albanian EUR studios). */
  countryCode?:    string;
  /** False when the artist's studio is off Discover: the page still opens, and asks search engines not to list it. */
  listedOnDiscover?: boolean;
}

/** The newest Bank of Albania EUR/ALL official rate (lek per euro). */
export interface ExchangeRateResponse {
  rate:     number;
  /** "yyyy-MM-dd" */
  rateDate: string;
  source:   string;
  /** More than 7 days old (BoA publishes on business days only). */
  isStale:  boolean;
}

export interface SharedDesignResponse {
  imageUrl:   string;
  title:      string;
  studioName: string;
  studioSlug: string;
  expiresAt:  string;
}

export interface NearbyStudioResponse {
  studioId:      string;
  name:          string;
  slug:          string;
  city:          string;
  coverImageUrl: string | null;
  distanceKm:    number;
  artistCount:   number;
  averageRating: number | null;  // null = no reviews
  reviewCount:   number;
}

export interface ReviewResponse {
  id:                string;
  authorName:        string;
  rating:            number;
  body:              string;
  createdAt:         string;
  isVerifiedBooking: boolean;
  ownerResponse:     string | null;
  ownerResponseAt:   string | null;
}

/**
 * A public review list with its own summary. `reviews` is the newest 50; `averageRating` and
 * `reviewCount` cover every review and come from the server's one rounding rule (exact mean, one
 * decimal, half up), so this header and the page's own rating are always the same number.
 */
export interface ReviewListResponse {
  reviews:       ReviewResponse[];
  averageRating: number | null;  // null = no reviews
  reviewCount:   number;
}

export interface DesignCatalogItemResponse {
  id:          string;
  title:       string;
  description: string | null;
  price:       number | null;
  artistId:    string;
  artistName:  string;
  imageUrl:    string | null;
  currency:    string;
}

export interface PortfolioImageResponse {
  imageId:             string;
  imageUrl:            string;
  style:               string | null;   // nullable — untagged images are valid
  category:            string | null;   // nullable — uncategorized images are valid; fresh/healed/design
  artistName:          string;
  artistSlug:          string;
  studioName:          string;
  studioSlug:          string;
  averageRating:       number | null;
  reviewCount:         number;
  imageAverageRating:  number | null;
  imageReviewCount:    number;
  distanceKm:          number | null;
  viewCount:           number;
}

export interface PortfolioImageReviewArgs {
  imageId: string;
  rating:  number;
  body:    string;
}

/** One artist under the search field (REDESIGN-INK P2): the public artist page's own fields only. */
export interface ArtistSuggestion {
  name:            string;
  slug:            string;
  studioName:      string;
  city:            string;
  specializations: string[];
}

export interface SearchSuggestionsResponse {
  artists: ArtistSuggestion[];
}

export interface NearbyStudiosArgs {
  lat:      number;
  lng:      number;
  radiusKm: number;
}

export interface CreateReviewArgs {
  slug:          string;
  appointmentId: string;
  rating:        number;
  body:          string;
}

export interface ReviewableAppointmentResponse {
  id:              string;
  date:            string;
  durationMinutes: number;
  /** S01: the appointment's studio's IANA zone, so the picker names the visit's day on the studio's calendar.
   *  Null only if the studio row is missing; the picker then shows "Time unavailable", never the viewer's zone. */
  studioTimezone:  string | null;
}

export interface ArtistInstagramPostResponse {
  id:               string;
  instagramMediaId: string;
  mediaUrl:         string | null;
  thumbnailUrl:     string | null;
  caption:          string | null;
  mediaType:        string;
  postedAt:         string;
  isVisible:        boolean;
}

// ── Guest checkout booking (2026-08-31) ─────────────────────────────────────

export interface PublicBookingArtistResponse {
  artistId:        string;
  name:            string;
  avatarUrl:       string | null;
  specializations: string[];
  hourlyRate:      number | null;
}

export interface PublicServiceResponse {
  id:              string;
  name:            string;
  description:     string | null;
  durationMinutes: number;
  price:           number | null;
  depositAmount:   number | null;
}

export interface PublicDepositRuleResponse {
  name:          string;
  amountFixed:   number | null;
  amountPercent: number | null;
}

export interface PublicAvailableSlotsArgs {
  slug:            string;
  artistId?:       string;
  /** Studio-local dates, "YYYY-MM-DD", at most 14 days apart. */
  from:            string;
  to:              string;
  durationMinutes: number;
  /** The booking will ask for a deposit: the server cuts the list at the 50-day card-deposit limit when it applies. */
  cardDepositExpected?: boolean;
}

export interface PublicCheckSlotAvailabilityArgs {
  slug:             string;
  artistId?:        string;
  date:             string;
  durationMinutes:  number;
}

export interface CreateGuestAppointmentRequest {
  firstName:       string;
  lastName:        string;
  email:           string;
  phone:           string;
  marketingOptIn:  boolean;
  booking: {
    artistId:        string | null;
    clientId:        string;
    date:            string;
    durationMinutes: number;
    serviceId?:      string | null;
    notes:           string | null;
    tattooDescription:          string;
    style?:                     string | null;
    safetyNotes?:               string | null;
    desiredPlacementLocations?: string[];
    referralSource?:            string | null;
    referralSourceOther?:       string | null;
    referralCode?:              string | null;
    images?: { url: string; category: string }[];
    promoCode?: string | null;
    // C09: see CreateAppointmentRequest.waitlistClaimToken.
    waitlistClaimToken?: string | null;
  };
}

// Deliberately the same shape whether the booking succeeded or the email collided with an
// existing account (enumeration-resistance, 2026-09-01) — never assume `message` implies
// success; disambiguation happens only via the email the guest receives.
export interface GuestBookingAckResponse {
  message: string;
}

export interface PresignGuestUploadArgs {
  slug:        string;
  contentType: string;
  category:    "area" | "reference";
  /** The file's size in bytes. Required: the server refuses a file over the limit. */
  sizeBytes:   number;
}

export interface PortfolioFeedArgs {
  lat?:      number;
  lng?:      number;
  radiusKm:  number;
  page:      number;
  pageSize?: number;
  style?:    string;
  category?: string;
  search?:   string;
  /** Absent = newest first. "nearest" needs lat and lng (the API refuses it without them). */
  sort?:     FeedSort;
}

/** One page of the feed: the photos, and how many there are over every page (the X-Total-Count header). */
export interface PortfolioFeedPage {
  items: PortfolioImageResponse[];
  /** NaN when the answer had no such header: show no number rather than a wrong one. */
  total: number;
}

function toFeedPage(items: PortfolioImageResponse[], meta: FetchBaseQueryMeta | undefined): PortfolioFeedPage {
  return { items, total: Number(meta?.response?.headers.get("X-Total-Count") ?? NaN) };
}

/** One feed (one cache entry): everything but the page, which the infinite query carries itself. */
export type PortfolioFeedPagesArgs = Omit<PortfolioFeedArgs, "page">;

export const PORTFOLIO_FEED_PAGE_SIZE = 24;

function portfolioFeedUrl(
  { lat, lng, radiusKm, page, pageSize = PORTFOLIO_FEED_PAGE_SIZE, style, category, search, sort }: PortfolioFeedArgs,
): string {
  const params = new URLSearchParams();
  params.set("radiusKm", String(radiusKm));
  params.set("page",     String(page));
  params.set("pageSize", String(pageSize));
  if (lat != null) params.set("lat", String(lat));
  if (lng != null) params.set("lng", String(lng));
  if (style)        params.set("style",    style);
  if (category)     params.set("category", category);
  if (search)       params.set("search", search);
  if (sort)         params.set("sort",   sort);
  return `portfolio/feed?${params.toString()}`;
}

// A new rating changes numbers on screens other than the one it was given on: the Discover feed shows each tattoo's
// and its artist's average, the studio cards show the studio's. Only after a rating that was
// saved: a refused one changed nothing.
const RATING_SHOWN_ELSEWHERE = ["PortfolioFeed", "NearbyStudios"] as const;

// Attaches the JWT when available so authenticated endpoints (e.g. POST reviews)
// work without triggering the global session-expired redirect for anonymous calls.
// withReloadPrompt: an answer that asks for a reload (the guest upload URL asked for without a size, from a
// tab running an older app) also shows the "TattooOS has been updated" bar, as shared/api/baseQuery does.
const publicBaseQuery = withReloadPrompt(fetchBaseQuery({
  baseUrl: "/api/v1/public/",
  prepareHeaders: (headers, { getState }) => {
    const token = (getState() as RootState).auth?.token;
    if (token) headers.set("Authorization", `Bearer ${token}`);
    return headers;
  },
}));

export interface PublicPlanPriceResponse {
  interval: string;
  price:    number;
}

// A launch offer on a plan (LP2, 2026-12-04; sent by the API since W1 S5a, 6 Dec: null unless checkout charges it,
// i.e. LaunchOffer:EndsAtUtc is set and in the future). `prices` are the amounts checkout really charges while the
// offer runs; the page never derives them from percentOff.
export interface PublicPlanOfferResponse {
  percentOff: number;
  /** ISO 8601, UTC. */
  endsAtUtc:  string;
  prices:     PublicPlanPriceResponse[];
}

// Anonymous marketing view of a subscription tier (GET /public/plans). A null limit
// means unlimited.
export interface PublicPlanResponse {
  name:                      string;
  currency:                  string;
  prices:                    PublicPlanPriceResponse[];
  yearlyMonthsFree:          number | null;
  allowBrandingRemoval:      boolean;
  allowMarketingCampaigns:   boolean;
  allowApiAccess:            boolean;
  maxArtists:                number | null;
  maxAppointmentsPerMonth:   number | null;
  maxNotificationsPerMonth:  number | null;
  maxStorageGb:              number | null;
  maxLocations:              number | null;
  /** W3 adds it. Until then it is absent and the pricing page labels maxNotificationsPerMonth "reminders". */
  maxSmsPerMonth?:           number | null;
  /** CMP1: campaign emails per calendar month; null = unlimited, 0 = none. Not shown on the pricing page yet. */
  maxCampaignEmailsPerMonth?: number | null;
  /** Shown only while it has not ended (LP2 §4). Null unless the launch offer is configured and open (W1 S5a). */
  offer?:                    PublicPlanOfferResponse | null;
  /** W2: the trial length in days (14 on paid plans, null on Free). Optional so older responses still type-check;
   *  the pricing page reads it through trialDaysFrom, which falls back to TRIAL_DAYS. */
  trialDays?:                number | null;
  // W9 (9 Dec 2026): the API still sends `trialEndsOnFree` (always true) for browser tabs on an older bundle. This
  // bundle doesn't read it: a trial that ends always moves the studio to the Free plan.
  /** D29 step 1: true when the pricing page may show the "Cancel in the app any time. Export your
   *  clients, appointments and payments." line (server setting Pricing:ShowCancelExportLine). The same on every plan.
   *  Optional: absent reads as false (no line), via showCancelExportLineFrom. */
  showCancelExportLine?:     boolean;
}

export const publicApi = createApi({
  reducerPath: "publicApi",
  baseQuery: publicBaseQuery,
  tagTypes: [
    "PublicStudio", "PublicArtist", "SharedDesign", "NearbyStudios",
    "StudioReviews", "ArtistReviews", "PortfolioImageReviews", "PortfolioFeed",
    "StudioReportableAppointments", "ArtistReportableAppointments", "DesignCatalog", "PublicPlans",
  ],
  endpoints: (builder) => ({
    getPublicPlans: builder.query<PublicPlanResponse[], void>({
      query: () => "plans",
      providesTags: ["PublicPlans"],
    }),
    getPublicStudio: builder.query<PublicStudioResponse, string>({
      query: (slug) => `studios/${slug}`,
      providesTags: ["PublicStudio"],
    }),
    getCountryDefaultCurrency: builder.query<CountryDefaultCurrencyResponse, string>({
      query: (countryCode) => `countries/${countryCode}/default-currency`,
    }),
    getVisitorGeo: builder.query<VisitorGeoResponse, void>({
      query: () => "geo/visitor",
    }),
    // BoA publishes at most once per business day; the API also sends Cache-Control max-age=600.
    getEurAllRate: builder.query<ExchangeRateResponse, void>({
      query: () => "exchange-rates/eur-all",
      keepUnusedDataFor: 600,
    }),
    getPublicArtist: builder.query<PublicArtistResponse, string>({
      query: (slug) => `artists/${slug}`,
      providesTags: ["PublicArtist"],
    }),
    getSharedDesign: builder.query<SharedDesignResponse, string>({
      query: (token) => `designs/share/${token}`,
      providesTags: ["SharedDesign"],
      // Evict immediately on unmount — a token that expires between visits must never
      // be served from cache showing an image that the backend would now 404 on.
      keepUnusedDataFor: 0,
    }),
    getNearbyStudios: builder.query<NearbyStudioResponse[], NearbyStudiosArgs>({
      query: ({ lat, lng, radiusKm }) =>
        `studios/nearby?lat=${lat}&lng=${lng}&radiusKm=${radiusKm}`,
      providesTags: ["NearbyStudios"],
    }),
    // The search field's artist suggestions (REDESIGN-INK P2.3): the words the parser didn't read as a style or a
    // city, 2 to 60 characters (the API's validator; the caller skips shorter text and trims longer).
    getSearchSuggestions: builder.query<SearchSuggestionsResponse, string>({
      query: (q) => `search/suggestions?q=${encodeURIComponent(q)}`,
    }),
    getDesignCatalog: builder.query<DesignCatalogItemResponse[], string>({
      query: (slug) => `studios/${slug}/design-catalog`,
      providesTags: ["DesignCatalog"],
    }),
    // One page of the feed (the home page's "Latest work" row).
    getPortfolioFeed: builder.query<PortfolioFeedPage, PortfolioFeedArgs>({
      query: portfolioFeedUrl,
      transformResponse: toFeedPage,
      providesTags: ["PortfolioFeed"],
      // Evict immediately on unmount — navigating back to /discover always
      // fetches fresh data; newly uploaded images won't hide behind stale cache.
      keepUnusedDataFor: 0,
    }),
    // The Discover feed with "Load more": every loaded page lives in ONE cache entry. When the "PortfolioFeed" tag is
    // invalidated (a new rating), RTK Query fetches each loaded page again, in order, and swaps the list in place, so
    // the numbers update without a reload and the visitor stays where they scrolled to. Before 7 Dec 2026 the
    // component kept its own list and only the last page was subscribed: a refetch would have appended that page a
    // second time and left the earlier pages stale.
    getPortfolioFeedPages: builder.infiniteQuery<PortfolioFeedPage, PortfolioFeedPagesArgs, number>({
      infiniteQueryOptions: {
        initialPageParam: 1,
        // A full page means there may be another; a short one is the end. The page's own length, not the total, so
        // "Load more" doesn't depend on a header.
        getNextPageParam: (lastPage, _allPages, lastPageParam, _allPageParams, queryArg) =>
          lastPage.items.length >= (queryArg.pageSize ?? PORTFOLIO_FEED_PAGE_SIZE) ? lastPageParam + 1 : undefined,
      },
      query: ({ queryArg, pageParam }) => portfolioFeedUrl({ ...queryArg, page: pageParam }),
      transformResponse: toFeedPage,
      providesTags: ["PortfolioFeed"],
      keepUnusedDataFor: 0,
    }),
    recordArtistView: builder.mutation<void, string>({
      query: (slug) => ({ url: `artists/${slug}/view`, method: "POST" }),
    }),
    getStudioReviews: builder.query<ReviewListResponse, string>({
      query: (slug) => `studios/${slug}/reviews`,
      providesTags: (_result, _err, slug) => [{ type: "StudioReviews", id: slug }],
    }),
    getArtistReviews: builder.query<ReviewListResponse, string>({
      query: (slug) => `artists/${slug}/reviews`,
      providesTags: (_result, _err, slug) => [{ type: "ArtistReviews", id: slug }],
    }),
    // Which of the caller's completed appointments at this studio/artist don't yet
    // have a review — powers the "which visit are you reviewing?" picker. Shares the
    // StudioReviews/ArtistReviews tag so submitting a review refreshes both lists.
    getReviewableStudioAppointments: builder.query<ReviewableAppointmentResponse[], string>({
      query: (slug) => `studios/${slug}/reviews/eligible-appointments`,
      providesTags: (_result, _err, slug) => [{ type: "StudioReviews", id: slug }],
    }),
    getReviewableArtistAppointments: builder.query<ReviewableAppointmentResponse[], string>({
      query: (slug) => `artists/${slug}/reviews/eligible-appointments`,
      providesTags: (_result, _err, slug) => [{ type: "ArtistReviews", id: slug }],
    }),
    createStudioReview: builder.mutation<void, CreateReviewArgs>({
      query: ({ slug, appointmentId, rating, body }) => ({
        url:    `studios/${slug}/reviews`,
        method: "POST",
        body:   { appointmentId, rating, body },
      }),
      // The studio page's own rating changes too, not only the list.
      invalidatesTags: (_result, error, { slug }) => [
        { type: "StudioReviews", id: slug }, "PublicStudio", ...(error ? [] : RATING_SHOWN_ELSEWHERE),
      ],
    }),
    createArtistReview: builder.mutation<void, CreateReviewArgs>({
      query: ({ slug, appointmentId, rating, body }) => ({
        url:    `artists/${slug}/reviews`,
        method: "POST",
        body:   { appointmentId, rating, body },
      }),
      // The artist page's rating and the studio page's artist card change too.
      invalidatesTags: (_result, error, { slug }) => [
        { type: "ArtistReviews", id: slug }, "PublicArtist", "PublicStudio", ...(error ? [] : RATING_SHOWN_ELSEWHERE),
      ],
    }),
    getPortfolioImageReviews: builder.query<ReviewListResponse, string>({
      query: (imageId) => `portfolio/${imageId}/reviews`,
      providesTags: (_result, _err, imageId) => [{ type: "PortfolioImageReviews", id: imageId }],
    }),
    createPortfolioImageReview: builder.mutation<void, PortfolioImageReviewArgs>({
      query: ({ imageId, rating, body }) => ({
        url:    `portfolio/${imageId}/reviews`,
        method: "POST",
        body:   { rating, body },
      }),
      // The feed tile and the lightbox header show this tattoo's average, and the feed ranks by it.
      invalidatesTags: (_result, error, { imageId }) => [
        { type: "PortfolioImageReviews", id: imageId }, ...(error ? [] : RATING_SHOWN_ELSEWHERE),
      ],
    }),
    getArtistInstagramPosts: builder.query<ArtistInstagramPostResponse[], string>({
      query: (slug) => `artists/${slug}/instagram-posts`,
    }),
    // Every real appointment the caller has with this studio/artist, regardless of status —
    // deliberately NOT restricted to completed/unreported like the reviews equivalent above
    // (see FileArtistConductReportCommand's doc comment for why).
    getReportableStudioAppointments: builder.query<ReportableAppointment[], string>({
      query: (slug) => `studios/${slug}/reports/reportable-appointments`,
      providesTags: (_result, _err, slug) => [{ type: "StudioReportableAppointments", id: slug }],
    }),
    getReportableArtistAppointments: builder.query<ReportableAppointment[], string>({
      query: (slug) => `artists/${slug}/reports/reportable-appointments`,
      providesTags: (_result, _err, slug) => [{ type: "ArtistReportableAppointments", id: slug }],
    }),
    fileStudioConductReport: builder.mutation<void, { slug: string; body: FileConductReportArgs }>({
      query: ({ slug, body }) => ({ url: `studios/${slug}/reports`, method: "POST", body }),
    }),
    fileArtistConductReport: builder.mutation<void, { slug: string; body: FileConductReportArgs }>({
      query: ({ slug, body }) => ({ url: `artists/${slug}/reports`, method: "POST", body }),
    }),

    // ── Guest checkout booking ────────────────────────────────────────────
    getPublicBookingArtists: builder.query<PublicBookingArtistResponse[], string>({
      query: (slug) => `studios/${slug}/booking/artists`,
    }),
    checkPublicSlotAvailability: builder.query<SlotAvailabilityResponse, PublicCheckSlotAvailabilityArgs>({
      query: ({ slug, artistId, date, durationMinutes }) => ({
        url:    `studios/${slug}/booking/availability`,
        params: { ...(artistId ? { artistId } : {}), date, durationMinutes },
      }),
      keepUnusedDataFor: 0,
    }),
    // The guest page's slot list (C03), the public sibling of appointments/available-slots. A preview, never cached.
    getPublicAvailableSlots: builder.query<AvailableSlotsResponse, PublicAvailableSlotsArgs>({
      query: ({ slug, artistId, from, to, durationMinutes, cardDepositExpected }) => ({
        url:    `studios/${slug}/booking/available-slots`,
        params: {
          ...(artistId ? { artistId } : {}),
          from,
          to,
          durationMinutes,
          ...(cardDepositExpected ? { cardDepositExpected: true } : {}),
        },
      }),
      keepUnusedDataFor: 0,
    }),
    getPublicDepositRule: builder.query<PublicDepositRuleResponse | null, string>({
      query: (slug) => `studios/${slug}/booking/deposit-rule`,
    }),
    getPublicServices: builder.query<PublicServiceResponse[], string>({
      query: (slug) => `studios/${slug}/booking/services`,
    }),
    createGuestAppointment: builder.mutation<
      GuestBookingAckResponse,
      { slug: string; body: CreateGuestAppointmentRequest }
    >({
      query: ({ slug, body }) => ({ url: `studios/${slug}/book`, method: "POST", body }),
    }),
    presignGuestUpload: builder.mutation<PresignUploadResponse, PresignGuestUploadArgs>({
      query: ({ slug, contentType, category, sizeBytes }) => ({
        url:    `studios/${slug}/booking/presign`,
        method: "POST",
        body:   { contentType, category, sizeBytes },
      }),
    }),
  }),
});

export const {
  useGetPublicPlansQuery,
  useGetPublicStudioQuery,
  useGetCountryDefaultCurrencyQuery,
  useGetVisitorGeoQuery,
  useGetEurAllRateQuery,
  useGetPublicArtistQuery,
  useGetSharedDesignQuery,
  useGetNearbyStudiosQuery,
  useGetSearchSuggestionsQuery,
  useGetDesignCatalogQuery,
  useGetPortfolioFeedQuery,
  useGetPortfolioFeedPagesInfiniteQuery,
  useRecordArtistViewMutation,
  useGetStudioReviewsQuery,
  useGetArtistReviewsQuery,
  useGetReviewableStudioAppointmentsQuery,
  useGetReviewableArtistAppointmentsQuery,
  useCreateStudioReviewMutation,
  useCreateArtistReviewMutation,
  useGetPortfolioImageReviewsQuery,
  useCreatePortfolioImageReviewMutation,
  useGetArtistInstagramPostsQuery,
  useGetReportableStudioAppointmentsQuery,
  useGetReportableArtistAppointmentsQuery,
  useFileStudioConductReportMutation,
  useFileArtistConductReportMutation,
  useGetPublicBookingArtistsQuery,
  useCheckPublicSlotAvailabilityQuery,
  useGetPublicAvailableSlotsQuery,
  useGetPublicDepositRuleQuery,
  useGetPublicServicesQuery,
  useCreateGuestAppointmentMutation,
  usePresignGuestUploadMutation,
} = publicApi;
