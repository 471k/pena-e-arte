import { useEffect, useRef } from "react";
import type { FieldValues, UseFormReturn } from "react-hook-form";
import { z } from "zod";

// What an owner typed on /register, kept in this tab's sessionStorage so a refresh doesn't lose it (SIGNUP-FIXES S2).
// It holds the email and the studio's address, so: this tab only, cleared after a successful sign-up, never sent or
// logged. NEVER the password, its confirmation, or a Google/Apple provider or token: those have no field below, and a
// form value without a field here is not stored.

const KEY = "tattooos.register.draft.v1";
const SAVE_AFTER_MS = 500;

const draftSchema = z.object({
  mode: z.enum(["studio", "solo"]),
  email: z.string(),
  studio: z.object({
    name: z.string(),
    slug: z.string(),
    slugEdited: z.boolean(),
    countryCode: z.string().length(2),
    countryEdited: z.boolean(),
    addressLine1: z.string(),
    addressLine2: z.string(),
    postalCode: z.string(),
    city: z.string(),
    cityEdited: z.boolean(),
    /** null = no pin yet. */
    latitude: z.number().nullable(),
    longitude: z.number().nullable(),
    nipt: z.string(),
    currency: z.string(),
    currencyEdited: z.boolean(),
  }),
  solo: z.object({
    firstName: z.string(),
    lastName: z.string(),
    email: z.string(),
    countryCode: z.string().length(2),
    countryEdited: z.boolean(),
    currency: z.string(),
    currencyEdited: z.boolean(),
  }),
});

export type RegisterDraft = z.infer<typeof draftSchema>;

// sessionStorage can throw (blocked site data, a full quota) and can hold anything: every failure means "no draft".

export function readRegisterDraft(): RegisterDraft | null {
  try {
    const parsed = draftSchema.safeParse(JSON.parse(sessionStorage.getItem(KEY) ?? "null"));
    return parsed.success ? parsed.data : null;
  } catch {
    return null;
  }
}

function writeRegisterDraft(draft: RegisterDraft): void {
  try {
    // parse() keeps only the fields named above, so nothing else can end up in storage.
    sessionStorage.setItem(KEY, JSON.stringify(draftSchema.parse(draft)));
  } catch {
    // no draft
  }
}

function clearRegisterDraft(): void {
  try {
    sessionStorage.removeItem(KEY);
  } catch {
    // nothing stored
  }
}

/** Calls back on every change of a form's values, typed or set by code; returns the unsubscribe. */
export type WatchValues = (onChange: () => void) => () => void;

export function watchValuesOf<Values extends FieldValues>(form: UseFormReturn<Values>): WatchValues {
  return (onChange) => form.subscribe({ formState: { values: true }, callback: onChange });
}

/**
 * Saves the draft shortly after the last change, and at once when the page goes away. Call the returned function after
 * a successful sign-up: it removes the draft and stops the saving.
 */
export function useSaveRegisterDraft(collect: () => RegisterDraft, forms: readonly WatchValues[]): () => void {
  const latest = useRef({ collect, forms });
  const finished = useRef(false);
  useEffect(() => {
    latest.current = { collect, forms };
  });

  useEffect(() => {
    let timer: ReturnType<typeof setTimeout> | undefined;
    const save = () => {
      clearTimeout(timer);
      timer = undefined;
      if (!finished.current) writeRegisterDraft(latest.current.collect());
    };
    const saveSoon = () => {
      clearTimeout(timer);
      timer = setTimeout(save, SAVE_AFTER_MS);
    };
    const saveIfWaiting = () => {
      if (timer !== undefined) save();
    };
    const stops = latest.current.forms.map((watchValues) => watchValues(saveSoon));
    window.addEventListener("pagehide", saveIfWaiting);
    return () => {
      stops.forEach((stop) => stop());
      window.removeEventListener("pagehide", saveIfWaiting);
      saveIfWaiting();
    };
  }, []);

  return () => {
    finished.current = true;
    clearRegisterDraft();
  };
}
