import { useMemo, useState } from "react";
import { useForm, Controller } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { ArrowLeft, CheckCircle, ClipboardList, Loader2 } from "lucide-react";
import { useNavigate, useSearchParams } from "react-router-dom";
import { useGoBack } from "@/shared/hooks";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Textarea } from "@/shared/components/ui/textarea";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/shared/components/ui/select";
import { useCurrentUser } from "@/shared/hooks/useCurrentUser";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetMyAppointmentsQuery } from "@/features/appointments/appointmentsApi";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { AppointmentPickerProblem } from "./AppointmentPickerProblem";
import { useGetActiveConsentTemplateQuery } from "@/features/forms/consentFormsApi";
import { useSubmitIntakeFormMutation, useGetActiveIntakeFormTemplateQuery } from "../intakeFormsApi";
import type { IntakeFormFieldDefinition } from "../form.types";
import { FormErrorSummary, type FormErrorItem } from "@/shared/components/FormErrorSummary";
import { UnsavedChangesGuard } from "@/shared/components/UnsavedChangesGuard";
import { extraErrorItem, rhfErrorItems } from "@/shared/utils/formErrorItems";
import { usePresignedUpload } from "@/shared/hooks/usePresignedUpload";
import { generateUuid } from "@/shared/utils/uuid";
import { IntakeAttachmentField, INTAKE_ATTACHMENT_WAIT } from "./IntakeAttachmentField";
import { ConfirmEmailFirst } from "@/features/auth/components/ConfirmEmailFirst";
import { isEmailNotConfirmed } from "@/shared/utils/apiError";

const DEFAULT_CONSENT_TEXT =
  "By submitting this form, you consent to sharing your medical history and " +
  "other health-related information you provide here with the studio, for the " +
  "purpose of preparing for and conducting your tattoo session.";

// formData's own min-length rule is enforced imperatively in onSubmit instead of here — it only
// applies on the no-template fallback path (see MIN_FORM_DATA_LENGTH below), while the
// template path validates its own per-field `required` flags instead.
const schema = z.object({
  formData:        z.string().optional(),
  appointmentId:   z.string().optional(),
  // Set by the attachment picker from the upload's answer, never typed (RUN12). The server checks it is this studio's.
  fileUrl:         z.string().optional(),
  consentAccepted: z.boolean().refine((v) => v === true, "You must consent before submitting"),
});

type FormValues = z.infer<typeof schema>;

const MIN_FORM_DATA_LENGTH = 10;

type DynamicFieldValue = string | boolean;

function defaultValueFor(field: IntakeFormFieldDefinition): DynamicFieldValue {
  return field.type === "Checkbox" ? false : "";
}

function DynamicIntakeField({
  field,
  value,
  onChange,
  error,
  disabled,
  index,
}: {
  field:    IntakeFormFieldDefinition;
  value:    DynamicFieldValue;
  onChange: (v: DynamicFieldValue) => void;
  error?:   string;
  disabled: boolean;
  index:    number;
}) {
  const id = `dynamic-field-${index}`;

  return (
    <div className="space-y-1.5">
      {field.type !== "Checkbox" && (
        <Label htmlFor={id}>
          {field.label}{field.required && <span aria-hidden="true"> *</span>}
        </Label>
      )}

      {field.type === "Text" && (
        <Input
          id={id}
          value={value as string}
          disabled={disabled}
          onChange={(e) => onChange(e.target.value)}
          className={cn(error && "border-destructive-text")}
        />
      )}
      {field.type === "Textarea" && (
        <Textarea
          id={id}
          rows={4}
          value={value as string}
          disabled={disabled}
          onChange={(e) => onChange(e.target.value)}
          className={cn("resize-none", error && "border-destructive-text")}
        />
      )}
      {field.type === "Date" && (
        <Input
          id={id}
          type="date"
          value={value as string}
          disabled={disabled}
          onChange={(e) => onChange(e.target.value)}
          className={cn(error && "border-destructive-text")}
        />
      )}
      {field.type === "Select" && (
        <Select value={(value as string) || undefined} onValueChange={onChange} disabled={disabled}>
          <SelectTrigger id={id} className={cn(error && "border-destructive-text")}>
            <SelectValue placeholder="Select…" />
          </SelectTrigger>
          <SelectContent>
            {(field.options ?? []).map((opt) => (
              <SelectItem key={opt} value={opt}>{opt}</SelectItem>
            ))}
          </SelectContent>
        </Select>
      )}
      {field.type === "Checkbox" && (
        <label htmlFor={id} className="flex items-center gap-2 cursor-pointer select-none text-sm">
          <input
            id={id}
            type="checkbox"
            checked={value as boolean}
            disabled={disabled}
            onChange={(e) => onChange(e.target.checked)}
            className="h-4 w-4 rounded border-input accent-primary"
          />
          {field.label}{field.required && <span aria-hidden="true"> *</span>}
        </label>
      )}

      {error && <p className="text-xs text-destructive-text">{error}</p>}
    </div>
  );
}

export function SubmitIntakeFormPage() {
  useDocumentMeta({ title: "Submit Intake Form — TattooOS", canonical: "/forms/intake/new" });

  const navigate = useNavigate();
  const goBack = useGoBack("/my-appointments");
  const user = useCurrentUser();

  const { data: appointments, isLoading: apptsLoading, isError: apptsError, refetch: refetchAppts } =
    useGetMyAppointmentsQuery();
  // Dates show in the studio's zone (S01), so the picker waits for it like it waits for the list.
  const { zone, retry: retryZone } = useStudioZone();
  const loadingAppts = apptsLoading || zone.status === "loading";
  const relevantAppointments = appointments?.filter(
    (a) => a.status === "Pending" || a.status === "Confirmed",
  );
  const { data: activeTemplate } = useGetActiveConsentTemplateQuery({ kind: "IntakeFormConsent" });
  const { data: intakeTemplate } = useGetActiveIntakeFormTemplateQuery();
  const [submitIntakeForm, { isLoading, isSuccess, isError, error: submitError, reset: resetMutation }] =
    useSubmitIntakeFormMutation();

  const fields: IntakeFormFieldDefinition[] = useMemo(() => {
    if (!intakeTemplate) return [];
    try {
      const parsed = JSON.parse(intakeTemplate.fieldSchemaJson) as IntakeFormFieldDefinition[];
      return Array.isArray(parsed) ? parsed : [];
    } catch {
      return [];
    }
  }, [intakeTemplate]);

  // When a studio has an active, correctly-configured template, this drives the dynamic
  // fields; otherwise the page renders exactly today's single-textarea fallback.
  const hasTemplate = fields.length > 0;

  const [dynamicValues, setDynamicValues] = useState<Record<string, DynamicFieldValue>>({});
  const [dynamicErrors, setDynamicErrors] = useState<Record<string, string>>({});
  const [formDataError, setFormDataError] = useState<string | null>(null);

  function dynamicValueFor(field: IntakeFormFieldDefinition): DynamicFieldValue {
    return dynamicValues[field.label] ?? defaultValueFor(field);
  }

  // RUN12: the attachment is uploaded when it is picked; Submit waits for it.
  const attachmentUpload = usePresignedUpload();
  const [uploadSessionId] = useState(() => generateUuid());

  const [searchParams] = useSearchParams();
  const preselectedAppointmentId = searchParams.get("appointmentId") ?? undefined;

  const {
    register,
    control,
    handleSubmit,
    getValues,
    reset: resetForm,
    formState: { errors, isDirty },
  } = useForm<FormValues>({
    resolver:      zodResolver(schema),
    // S04: the error summary takes focus after a failed submit; the form library must not move it to a field after.
    shouldFocusError: false,
    // ?appointmentId= pre-selects the appointment (the client appointment page's readiness links here).
    defaultValues: { consentAccepted: false, appointmentId: preselectedAppointmentId },
  });

  // The answers kept outside the form library (the studio's own fields, or the fallback text). Checked on every
  // submit attempt, including one the form library already refused, so the error summary lists everything (S04).
  function validateExtras(): boolean {
    if (hasTemplate) {
      const nextErrors: Record<string, string> = {};
      for (const field of fields) {
        const v = dynamicValueFor(field);
        const empty = field.type === "Checkbox" ? v !== true : !String(v).trim();
        if (field.required && empty) nextErrors[field.label] = "This field is required.";
      }
      setDynamicErrors(nextErrors);
      return Object.keys(nextErrors).length === 0;
    }
    const trimmed = (getValues("formData") ?? "").trim();
    if (trimmed.length < MIN_FORM_DATA_LENGTH) {
      setFormDataError(`Please provide at least ${MIN_FORM_DATA_LENGTH} characters`);
      return false;
    }
    setFormDataError(null);
    return true;
  }

  // S04: one list of everything to fix (field names and messages only — never an answer), and a deliberate choice
  // before leaving with answers entered. Nothing is stored: drafts of health answers are phase D, not built.
  const [attempt, setAttempt] = useState(0);
  const errorItems: FormErrorItem[] = [
    ...(hasTemplate
      ? fields.flatMap((field, index) => extraErrorItem(`dynamic-field-${index}`, field.label, dynamicErrors[field.label]))
      : extraErrorItem("formData", "Medical history & notes", formDataError)),
    ...rhfErrorItems(errors, [
      { name: "fileUrl", label: "Attachment" },
      { name: "consentAccepted", label: "Consent" },
    ]),
  ];
  const hasEntered = isDirty || Object.keys(dynamicValues).length > 0;

  async function onSubmit(values: FormValues) {
    if (!user) return;
    if (attachmentUpload.isUploading) return;
    if (!validateExtras()) return;

    const formData = hasTemplate
      ? JSON.stringify(Object.fromEntries(fields.map((f) => [f.label, dynamicValueFor(f)])))
      : values.formData ?? "";

    const result = await submitIntakeForm({
      clientId:        user.id,
      formData,
      appointmentId:   values.appointmentId || null,
      fileUrl:         values.fileUrl || null,
      consentAccepted: values.consentAccepted,
    });
    if ("data" in result) {
      resetForm();
      setDynamicValues({});
      setDynamicErrors({});
      setFormDataError(null);
    }
  }

  if (isSuccess) {
    return (
      <div className="min-h-page bg-background flex items-center justify-center">
        <div className="text-center space-y-4 px-6">
          <CheckCircle aria-hidden="true" className="h-12 w-12 text-green-500 mx-auto" />
          <p className="text-base font-medium">Intake form submitted!</p>
          <p className="text-sm text-muted-foreground">
            Your studio has received your information.
          </p>
          <div className="flex gap-3 justify-center pt-2">
            <Button variant="outline" size="sm" onClick={resetMutation}>
              Submit another
            </Button>
            <Button size="sm" onClick={() => navigate("/my-appointments")}>
              Back to my bookings
            </Button>
          </div>
        </div>
      </div>
    );
  }

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-3 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <Button variant="ghost" size="sm" onClick={goBack} className="gap-1.5">
          <ArrowLeft className="h-4 w-4" />
        </Button>
        <div className="flex items-center gap-2">
          <ClipboardList className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Intake Form</span>
        </div>
      </header>

      <main className="max-w-lg mx-auto px-4 py-6">
        <p className="text-sm text-muted-foreground mb-6">
          {hasTemplate
            ? "Please fill out the details below your studio needs before your session — your studio's intake form may look different if your studio has customized it."
            : "Please share your medical history and any details your artist should know before your session."}
        </p>

        <form
          onSubmit={(e) => { setAttempt((n) => n + 1); void handleSubmit(onSubmit, () => { validateExtras(); })(e); }}
          className="space-y-5"
          noValidate
        >
          <UnsavedChangesGuard when={hasEntered && !isLoading} />
          <FormErrorSummary items={errorItems} attempt={attempt} />
          {hasTemplate ? (
            fields.map((field, index) => (
              <DynamicIntakeField
                key={`${field.label}-${index}`}
                field={field}
                value={dynamicValueFor(field)}
                onChange={(v) => setDynamicValues((prev) => ({ ...prev, [field.label]: v }))}
                error={dynamicErrors[field.label]}
                disabled={isLoading}
                index={index}
              />
            ))
          ) : (
            <div className="space-y-1.5">
              <Label htmlFor="formData">Medical history &amp; notes</Label>
              <Textarea
                id="formData"
                rows={6}
                placeholder="List any allergies, skin conditions, medications, or other relevant health information…"
                disabled={isLoading}
                {...register("formData")}
                className={cn("resize-none", formDataError && "border-destructive-text")}
              />
              {formDataError && (
                <p className="text-xs text-destructive-text">{formDataError}</p>
              )}
            </div>
          )}

          <div className="space-y-1.5">
            <Label htmlFor="appointmentId">Appointment (optional)</Label>
            <Controller
              control={control}
              name="appointmentId"
              render={({ field }) => (
                <Select
                  disabled={loadingAppts || isLoading}
                  value={field.value ?? ""}
                  onValueChange={(v) => field.onChange(v === "__none__" ? undefined : v)}
                >
                  <SelectTrigger id="appointmentId">
                    <SelectValue
                      placeholder={loadingAppts ? "Loading appointments…" : "Not linked to an appointment"}
                    />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value="__none__">Not linked to an appointment</SelectItem>
                    {relevantAppointments?.map((a) => (
                      <SelectItem key={a.id} value={a.id}>
                        {formatStudioTime(a.date, { day: "numeric", month: "short", year: "numeric" }, zone)}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              )}
            />
            {apptsError && <AppointmentPickerProblem reason="appointments" onRetry={() => void refetchAppts()} />}
            {!apptsError && zone.status === "error" && <AppointmentPickerProblem reason="timezone" onRetry={retryZone} />}
            {!loadingAppts && relevantAppointments?.length === 0 && (
              <p className="text-xs text-muted-foreground">
                You don't have any upcoming appointments to link this form to.
              </p>
            )}
          </div>

          <Controller
            control={control}
            name="fileUrl"
            render={({ field }) => (
              <IntakeAttachmentField
                id="fileUrl"
                value={field.value ?? ""}
                onChange={field.onChange}
                uploader={attachmentUpload}
                uploadSessionId={uploadSessionId}
                disabled={isLoading}
              />
            )}
          />

          <div className="space-y-2">
            <p className="text-sm font-medium">Consent</p>
            <div className="max-h-40 overflow-y-auto whitespace-pre-wrap rounded-md border bg-muted/20 p-3 text-xs text-foreground/90">
              {activeTemplate?.bodyText || DEFAULT_CONSENT_TEXT}
            </div>
            <label htmlFor="consentAccepted" className="flex items-start gap-2 cursor-pointer select-none">
              <input
                id="consentAccepted"
                type="checkbox"
                disabled={isLoading}
                {...register("consentAccepted")}
                className="mt-0.5 h-4 w-4 rounded border-input accent-primary"
              />
              <span className="text-sm text-muted-foreground">
                I consent to sharing this medical/health information with the studio.
              </span>
            </label>
            {errors.consentAccepted && (
              <p className="text-xs text-destructive-text">{errors.consentAccepted.message}</p>
            )}
          </div>

          <ConfirmEmailFirst error={submitError} />
          {isError && !isEmailNotConfirmed(submitError) && (
            <p className="text-sm text-destructive-text text-center">
              Failed to submit. Please try again.
            </p>
          )}

          <Button
            type="submit"
            className="w-full"
            disabled={isLoading}
            disabledReason={attachmentUpload.isUploading ? INTAKE_ATTACHMENT_WAIT : null}
          >
            {isLoading ? (
              <>
                <Loader2 className="h-4 w-4 animate-spin" />
                Submitting…
              </>
            ) : (
              "Submit Intake Form"
            )}
          </Button>
        </form>
      </main>
    </div>
  );
}
