import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef, useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { useNavigate } from "react-router-dom";
import { toast } from "sonner";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { tokensOf, useLoginMutation, useOauthLoginMutation, useRegisterStudioOwnerMutation } from "@/features/auth/authApi";
import { setCredentials, setPendingReferralCode } from "@/features/auth/authSlice";
import { useGetCountryDefaultCurrencyQuery, type VisitorGeoResponse } from "@/features/public/publicApi";
import { trackStudioSignUp } from "@/shared/ads/metaPixel";
import { decodeToken } from "@/shared/utils/jwt";
import { registrationTimezoneId } from "@/shared/utils/timezones";
import type { StudioResponse } from "../../studiosApi";
import { trialLengthDays } from "../../utils/referralTrial";
import { REGISTER_COPY } from "./registerCopy";
import type { RegisterDraft } from "./registerDraft";
import { studioServerSummary, summarize, type Summary } from "./registerErrors";
import {
  accountSchema, oauthAccountSchema, studioSchema, type AccountValues, type StudioValues,
} from "./registerSchemas";

/** The map's own button, where "Place your studio on the map" leads. */
export const PIN_BUTTON_ID = "pin-map-centre";

// Field -> control id, in the order the fields stand on the page.
const ACCOUNT_FIELDS = [
  ["email", "email"], ["password", "password"], ["confirmPassword", "confirmPassword"],
] as const;
const STUDIO_FIELDS = [
  ["name", "name"], ["slug", "slug"], ["countryCode", "countryCode"], ["addressLine1", "addressLine1"],
  ["latitude", PIN_BUTTON_ID], ["longitude", PIN_BUTTON_ID], ["addressLine2", "addressLine2"],
  ["postalCode", "postalCode"], ["city", "city"], ["nipt", "nipt"], ["currency", "currency"],
] as const;
const ACCOUNT_TARGETS: readonly string[] = ACCOUNT_FIELDS.map(([, target]) => target);

export interface OAuthChoice {
  provider: "google" | "apple";
  idToken: string;
}

/**
 * The studio sign-up: the account first, the studio second, and one request at the end that creates both or neither
 * (POST /auth/register/studio-owner). Each step is its own form, so each step's rules run on their own.
 */
export function useStudioSignUp({ draft, visitorGeo, forgetDraft }: {
  draft: RegisterDraft | null;
  visitorGeo: VisitorGeoResponse | undefined;
  forgetDraft: () => void;
}) {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const pendingReferralCode = useAppSelector((s) => s.auth.pendingReferralCode);
  const [registerStudioOwner] = useRegisterStudioOwnerMutation();
  const [login] = useLoginMutation();
  const [oauthLogin] = useOauthLoginMutation();

  const [step, setStep] = useState<1 | 2>(1);
  const [summary, setSummary] = useState<Summary | null>(null);
  const [oauth, setOauth] = useState<OAuthChoice | null>(null);

  const account = useForm<AccountValues>({
    resolver: zodResolver(oauth ? oauthAccountSchema : accountSchema),
    shouldFocusError: false, // the error summary takes the focus
    defaultValues: { email: draft?.email ?? "", password: "", confirmPassword: "" },
  });

  const studio = useForm<StudioValues>({
    resolver: zodResolver(studioSchema),
    shouldFocusError: false,
    defaultValues: {
      name:         draft?.studio.name ?? "",
      slug:         draft?.studio.slug ?? "",
      countryCode:  draft?.studio.countryCode ?? "AL",
      addressLine1: draft?.studio.addressLine1 ?? "",
      latitude:     draft?.studio.latitude ?? NaN,
      longitude:    draft?.studio.longitude ?? NaN,
      addressLine2: draft?.studio.addressLine2 ?? "",
      postalCode:   draft?.studio.postalCode ?? "",
      city:         draft?.studio.city ?? "",
      nipt:         draft?.studio.nipt ?? "",
      currency:     draft?.studio.currency ?? "",
    },
  });

  /** Fields the owner set by hand: what an address, the map or the country would fill in leaves them alone. */
  const edited = useRef({
    slug:     draft?.studio.slugEdited ?? false,
    city:     draft?.studio.cityEdited ?? false,
    country:  draft?.studio.countryEdited ?? false,
    currency: draft?.studio.currencyEdited ?? false,
  });

  const { setValue, getValues } = studio;
  const countryCode = useWatch({ control: studio.control, name: "countryCode" });
  const { data: countryDefault, isFetching: currencyLoading } = useGetCountryDefaultCurrencyQuery(
    countryCode,
    { skip: countryCode.length !== 2 },
  );

  // The server always answers ALL or EUR (ALL when the country's own currency isn't one of them); until it answers,
  // the field stays empty and required.
  useEffect(() => {
    if (!edited.current.currency && countryDefault?.currency) {
      setValue("currency", countryDefault.currency, { shouldValidate: true });
    }
  }, [countryDefault, setValue]);

  // The country starts as Albania, moves to where the visitor's IP is when that arrives, and then follows the typed or
  // pinned address. It never overrides a country the person picked or one an address already set. The address is read
  // (not watched): the effect re-runs when the lookup arrives, never on a keystroke.
  useEffect(() => {
    if (!edited.current.country && !getValues("addressLine1") && visitorGeo?.countryCode) {
      setValue("countryCode", visitorGeo.countryCode, { shouldValidate: true });
    }
  }, [visitorGeo, setValue, getValues]);

  // Moving between the steps replaces the whole form, so the focus goes to the new step's field.
  const focusNext = useRef<string | null>(null);
  useEffect(() => {
    if (focusNext.current) document.getElementById(focusNext.current)?.focus();
    focusNext.current = null;
  }, [step]);

  function goTo(nextStep: 1 | 2, focus: string): void {
    focusNext.current = focus;
    setSummary(null);
    setStep(nextStep);
  }

  async function next(): Promise<void> {
    await account.handleSubmit(
      () => goTo(2, "name"),
      (errors) => setSummary(summarize(errors, ACCOUNT_FIELDS)),
    )();
  }

  /** From the error summary: to the field, on the account step if that is where it stands. */
  function fix(target: string): void {
    if (step === 2 && ACCOUNT_TARGETS.includes(target)) {
      // The server refused the Google or Apple account (taken, or its sign-in ran out): the owner has to choose again.
      setOauth(null);
      goTo(1, target);
    } else {
      document.getElementById(target)?.focus();
    }
  }

  async function chooseOAuth(choice: OAuthChoice): Promise<void> {
    // Read for display only: the server checks the token's signature and takes the email from it itself.
    try {
      const parts = choice.idToken.split(".");
      if (parts.length !== 3) throw new Error("Malformed token");
      const claims = JSON.parse(atob(parts[1].replace(/-/g, "+").replace(/_/g, "/"))) as { email?: string };
      account.reset({ email: claims.email ?? "", password: "", confirmPassword: "" });
    } catch {
      // Still usable: the server reads the email from the checked token.
    }
    setSummary(null);
    setOauth(choice);
  }

  async function create(values: StudioValues): Promise<void> {
    setSummary(null);
    const { email, password } = account.getValues();

    let created: StudioResponse;
    try {
      created = await registerStudioOwner({
        studio: {
          name:         values.name,
          slug:         values.slug,
          city:         values.city,
          nipt:         values.nipt || undefined,
          addressLine1: values.addressLine1,
          addressLine2: values.addressLine2 || undefined,
          postalCode:   values.postalCode || undefined,
          latitude:     values.latitude,
          longitude:    values.longitude,
          ownerEmail:   email,
          countryCode:  values.countryCode,
          currency:     values.currency,
          timezone:     registrationTimezoneId(values.countryCode, visitorGeo?.countryCode, visitorGeo?.timeZone),
          ...(pendingReferralCode ? { referralCode: pendingReferralCode } : {}),
        },
        ...(oauth ? { oAuthProvider: oauth.provider, oAuthIdToken: oauth.idToken } : { password }),
      }).unwrap();
    } catch (err) {
      setSummary(studioServerSummary(err));
      return;
    }

    // The studio and its owner exist now, whatever happens next: sending the form again could only be refused.
    trackStudioSignUp(); // META-PIXEL: once per studio, before the sign-in; nothing without the visitor's yes
    forgetDraft();
    dispatch(setPendingReferralCode(null));
    // RUN8 REF2: the code was only checked by the registration itself; say what it really gave.
    if (pendingReferralCode) {
      toast.success(`Referral code applied: you get ${trialLengthDays(created.trialExpiresAt, Date.now())} days free.`);
    }

    try {
      const { accessToken, refreshToken } = tokensOf(oauth
        ? await oauthLogin({ provider: oauth.provider, idToken: oauth.idToken }).unwrap()
        : await login({ email, password }).unwrap());
      dispatch(setCredentials({ ...decodeToken(accessToken), refreshToken }));
      navigate("/dashboard", { replace: true });
    } catch {
      toast.success(REGISTER_COPY.signInAfter);
      navigate("/login", { replace: true });
    }
  }

  async function submit(): Promise<void> {
    await studio.handleSubmit(create, (errors) => setSummary(summarize(errors, STUDIO_FIELDS)))();
  }

  function draftOf(): Pick<RegisterDraft, "email" | "studio"> {
    const values = studio.getValues();
    return {
      email: account.getValues("email"),
      studio: {
        ...values,
        latitude:       Number.isNaN(values.latitude) ? null : values.latitude,
        longitude:      Number.isNaN(values.longitude) ? null : values.longitude,
        slugEdited:     edited.current.slug,
        cityEdited:     edited.current.city,
        countryEdited:  edited.current.country,
        currencyEdited: edited.current.currency,
      },
    };
  }

  return {
    step, summary, oauth, account, studio, edited, countryCode, currencyLoading,
    next, submit, fix, chooseOAuth, draftOf,
    back: () => goTo(1, "email"),
    forgetOAuth: () => setOauth(null),
  };
}

export type StudioSignUp = ReturnType<typeof useStudioSignUp>;
