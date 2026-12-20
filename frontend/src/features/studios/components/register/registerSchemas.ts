import { z } from "zod";
import { REGISTER_COPY } from "./registerCopy";

const email = z.string().min(1, "Email is required").max(256).email("Enter a valid email");

// The rules the server's password policy enforces, as on client sign-up and password reset. Checked here because the
// account is the first step: the server would only refuse the password after the studio step.
const newPassword = z
  .string()
  .min(8, "Password must be at least 8 characters")
  .regex(/[A-Z]/, "Needs an uppercase letter")
  .regex(/[a-z]/, "Needs a lowercase letter")
  .regex(/[0-9]/, "Needs a digit");

function passwordsMatch(data: { password: string; confirmPassword: string }, ctx: z.RefinementCtx): void {
  if (data.password !== data.confirmPassword)
    ctx.addIssue({ code: "custom", message: "Passwords do not match", path: ["confirmPassword"] });
}

/**
 * The studio form's two steps have a schema each, not one over both: zod skips a cross-field rule ("Passwords do not
 * match") while another field of the same object has the wrong type, and an unpinned map is NaN until step 2.
 */
export const accountSchema = z
  .object({ email, password: newPassword, confirmPassword: z.string() })
  .superRefine(passwordsMatch);

/** Google or Apple signs the owner in: the email comes from them and there is no password. */
export const oauthAccountSchema = z.object({ email, password: z.string(), confirmPassword: z.string() });

export const studioSchema = z.object({
  name: z.string().trim().min(1, "Studio name is required").max(200),
  slug: z
    .string()
    .min(1, "Web address is required")
    .max(100)
    .regex(/^[a-z0-9-]+$/, "The web address may only contain lowercase letters, numbers and hyphens."),
  countryCode: z.string().length(2, "Country is required"),
  addressLine1: z.string().trim().min(1, "Street address is required").max(300),
  latitude: z.number({ error: REGISTER_COPY.mapError }).min(-90).max(90),
  longitude: z.number({ error: REGISTER_COPY.mapError }).min(-180).max(180),
  addressLine2: z.string().max(150),
  postalCode: z.string().max(20),
  city: z.string().trim().min(1, "City is required").max(100),
  nipt: z
    .string()
    .trim()
    .refine((v) => v === "" || v.length === 10, "NIPT must be exactly 10 characters")
    .refine(
      (v) => v === "" || /^[A-Za-z]\d{8}[A-Za-z]$/.test(v),
      "NIPT format looks wrong — expected a letter, 8 digits, then a letter (e.g. L01234567A)",
    )
    .transform((v) => v.toUpperCase()),
  currency: z.string().min(1, "Please choose your studio's currency."),
});

export const soloSchema = z
  .object({
    firstName: z.string().min(1, "First name is required").max(100),
    lastName:  z.string().min(1, "Last name is required").max(100),
    email,
    password:  newPassword,
    confirmPassword: z.string(),
    countryCode: z.string().length(2),
    currency: z.string().min(1),
  })
  .superRefine(passwordsMatch);

export type AccountValues = z.infer<typeof accountSchema>;
export type StudioValues = z.infer<typeof studioSchema>;
export type SoloValues = z.infer<typeof soloSchema>;
