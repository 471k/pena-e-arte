import { zodResolver } from "@hookform/resolvers/zod";
import { useEffect, useRef, useState } from "react";
import { useForm, useWatch } from "react-hook-form";
import { useNavigate } from "react-router-dom";
import { useAppDispatch } from "@/app/hooks";
import { tokensOf, useLoginMutation, useRegisterSoloArtistMutation } from "@/features/auth/authApi";
import { setCredentials } from "@/features/auth/authSlice";
import { useGetCountryDefaultCurrencyQuery, type VisitorGeoResponse } from "@/features/public/publicApi";
import { decodeToken } from "@/shared/utils/jwt";
import { registrationTimezoneId } from "@/shared/utils/timezones";
import type { RegisterDraft } from "./registerDraft";
import { serverMessage, summarize, type Summary } from "./registerErrors";
import { soloSchema, type SoloValues } from "./registerSchemas";

const SOLO_FIELDS = [
  ["firstName", "solo-firstName"], ["lastName", "solo-lastName"], ["email", "solo-email"],
  ["password", "solo-password"], ["confirmPassword", "solo-confirmPassword"],
  ["countryCode", "solo-country"], ["currency", "solo-currency"],
] as const;

function browserRegion(): string {
  try {
    return new Intl.Locale(navigator.language).maximize().region ?? "AL";
  } catch {
    return "AL";
  }
}

/** The independent artist's one-step sign-up: the same fields and endpoint as before (SIGNUP-FIXES S5). */
export function useSoloSignUp({ draft, visitorGeo, forgetDraft }: {
  draft: RegisterDraft | null;
  visitorGeo: VisitorGeoResponse | undefined;
  forgetDraft: () => void;
}) {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const [registerSoloArtist] = useRegisterSoloArtistMutation();
  const [login] = useLoginMutation();
  const [summary, setSummary] = useState<Summary | null>(null);

  // The country defaults, in order, to: where the visitor's IP is (server GeoIP lookup, applied below when it
  // arrives), a best-effort browser-language guess, then Albania. This short form has no address to look up. The owner
  // can correct it with "Change currency", or later in Studio Settings.
  const form = useForm<SoloValues>({
    resolver: zodResolver(soloSchema),
    shouldFocusError: false, // the error summary takes the focus
    defaultValues: {
      firstName:   draft?.solo.firstName ?? "",
      lastName:    draft?.solo.lastName ?? "",
      email:       draft?.solo.email ?? "",
      password:    "",
      confirmPassword: "",
      countryCode: draft?.solo.countryCode ?? browserRegion(),
      currency:    draft?.solo.currency ?? "",
    },
  });
  const edited = useRef({
    country:  draft?.solo.countryEdited ?? false,
    currency: draft?.solo.currencyEdited ?? false,
  });

  const { setValue } = form;
  const countryCode = useWatch({ control: form.control, name: "countryCode" });
  const { data: countryDefault, isFetching: currencyLoading } = useGetCountryDefaultCurrencyQuery(
    countryCode,
    { skip: countryCode.length !== 2 },
  );

  // The IP lookup is async: apply it once it arrives, never over a country the person picked.
  useEffect(() => {
    if (!edited.current.country && visitorGeo?.countryCode) setValue("countryCode", visitorGeo.countryCode);
  }, [visitorGeo, setValue]);

  useEffect(() => {
    if (!edited.current.currency && countryDefault?.currency) setValue("currency", countryDefault.currency);
  }, [countryDefault, setValue]);

  async function create(values: SoloValues): Promise<void> {
    setSummary(null);
    try {
      await registerSoloArtist({
        firstName:   values.firstName,
        lastName:    values.lastName,
        email:       values.email,
        password:    values.password,
        countryCode: values.countryCode,
        currency:    values.currency || undefined,
        timezone:    registrationTimezoneId(values.countryCode, visitorGeo?.countryCode, visitorGeo?.timeZone),
      }).unwrap();
      forgetDraft();

      const { accessToken, refreshToken } = tokensOf(await login({ email: values.email, password: values.password }).unwrap());
      dispatch(setCredentials({ ...decodeToken(accessToken), refreshToken }));
      navigate("/dashboard", { replace: true });
    } catch (err) {
      setSummary({ serverError: serverMessage(err) });
    }
  }

  async function submit(): Promise<void> {
    await form.handleSubmit(create, (errors) => setSummary(summarize(errors, SOLO_FIELDS)))();
  }

  function draftOf(): RegisterDraft["solo"] {
    const { firstName, lastName, email, countryCode: country, currency } = form.getValues();
    return {
      firstName, lastName, email, countryCode: country, currency,
      countryEdited: edited.current.country,
      currencyEdited: edited.current.currency,
    };
  }

  return { form, summary, edited, countryCode, currencyLoading, submit, draftOf };
}

export type SoloSignUp = ReturnType<typeof useSoloSignUp>;
