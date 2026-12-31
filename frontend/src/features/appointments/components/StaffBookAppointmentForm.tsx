import { useMemo, useState, type ReactNode } from "react";
import { Link, Navigate } from "react-router-dom";
import { Controller, useForm, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { skipToken } from "@reduxjs/toolkit/query";
import { z } from "zod";
import { toast } from "sonner";
import { RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Textarea } from "@/shared/components/ui/textarea";
import { Select, SelectContent, SelectItem, SelectTrigger, SelectValue } from "@/shared/components/ui/select";
import { FormErrorSummary, type FormErrorItem } from "@/shared/components/FormErrorSummary";
import { StudioDateTimeNote } from "@/shared/components/StudioDateTimeNote";
import { UnsavedChangesGuard } from "@/shared/components/UnsavedChangesGuard";
import { useDebouncedSlotCheckArgs } from "@/shared/hooks/useDebouncedSlotCheckArgs";
import { apiErrorBody } from "@/shared/utils/apiError";
import { extraErrorItem, rhfErrorItems } from "@/shared/utils/formErrorItems";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import {
  checkStudioTime, studioTimeProblem, studioWallDate, studioWallInstant, toStudioInputValue, type WallDate,
} from "@/shared/utils/studioDay";
import { useGetArtistScheduleQuery, type ArtistResponse } from "@/features/artists/artistsApi";
import { clientName } from "@/features/clients/clientName";
import { useGetClientByIdQuery, type ClientResponse } from "@/features/clients/clientsApi";
import { NewClientDialog } from "@/features/clients/components/NewClientDialog";
import { useGetDepositRulesQuery } from "@/features/deposit-rules/depositRulesApi";
import type { DepositRuleResponse } from "@/features/deposit-rules/depositRule.types";
import { useGetServicesQuery } from "@/features/services/servicesApi";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useStudioZone } from "@/features/studios/useStudioZone";
import {
  useCheckSlotAvailabilityQuery, useCreateAppointmentMutation, useGetAvailableSlotsQuery, useGetBookingConfirmationQuery,
} from "../appointmentsApi";
import { estimateDeposit } from "../depositEstimate";
import { studioTimesHint } from "../onlyArtist";
import { describeSessionLength } from "../sessionLength";
import { DEFAULT_SESSION_LENGTH, SESSION_LENGTH_OPTIONS } from "../sessionLengthOptions";
import { isSlotTaken, slotRange } from "../slotList";
import type { StaffBookingLink } from "../staffBookingLink";
import { DepositReviewValue } from "./BookingSections";
import { ClientPicker } from "./ClientPicker";
import { FieldLabel } from "./FieldLabel";
import { ServiceChoiceSelect } from "./ServiceChoiceSelect";
import { SlotAvailabilityIndicator } from "./SlotAvailabilityIndicator";
import { SlotPicker } from "./SlotPicker";

/** The server's shortest notice (BookingContentValidationRules.MinimumLeadMinutes). It decides; this only says it sooner. */
const MINIMUM_LEAD_MINUTES = 30;
const MAX_TEXT = 2000;

const REVIEW_TIME: Intl.DateTimeFormatOptions = {
  weekday: "short", day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", hourCycle: "h23",
};

const schema = z.object({
  artistId:        z.string().min(1, "Select an artist"),
  serviceId:       z.string().nullable(),
  durationMinutes: z.number().int().positive(),
  // Read on the studio's wall clock, so "in the future" and "exists" need its zone: onSubmit checks them (S01).
  scheduledAt:     z.string().min(1, "Select date and time"),
  description:     z.string().max(MAX_TEXT, `At most ${MAX_TEXT} characters`),
  notes:           z.string().max(MAX_TEXT, `At most ${MAX_TEXT} characters`),
}).superRefine((values, ctx) => {
  if (!values.serviceId && !values.description.trim()) {
    ctx.addIssue({ code: z.ZodIssueCode.custom, path: ["description"], message: "Say in a few words what it's for" });
  }
});

type FormValues = z.infer<typeof schema>;

interface StaffBookAppointmentFormProps {
  /** Who can be booked: the studio's active artists for an owner, the artist themselves for an artist. */
  artists: ArtistResponse[];
  /** An artist books only for themselves (the server ignores any other artist they send). */
  ownCalendar: boolean;
  link: StaffBookingLink;
}

/**
 * An owner or an artist books for a client (STAFF-BOOKING): the short form for a call, a message or someone at the desk.
 * It is confirmed at once, so it always has an artist. The client's own form (BookAppointmentForm) asks for more, in
 * words meant for them, and sends a request.
 */
export function StaffBookAppointmentForm({ artists, ownCalendar, link }: StaffBookAppointmentFormProps) {
  const { zone, retry: retryZone } = useStudioZone();
  const studioTz = zone.status === "ready" ? zone.timeZone : null;
  const { data: studio } = useGetMyStudioQuery();
  const servicesQuery = useGetServicesQuery();
  const rulesQuery = useGetDepositRulesQuery();
  const { data: confirmation } = useGetBookingConfirmationQuery();
  const [createAppointment, { isLoading: saving }] = useCreateAppointmentMutation();

  // The client: the one the way in named, until someone is chosen here. `undefined` = nothing chosen here yet.
  const [picked, setPicked] = useState<ClientResponse | null | undefined>(undefined);
  const linkedQuery = useGetClientByIdQuery(link.clientId ?? skipToken);
  const linked = linkedQuery.data ?? null;
  const linkedProblem = picked !== undefined || !link.clientId ? null
    : linkedQuery.isError ? "This client couldn't be loaded. Choose them below."
    : linked?.archivedAt ? `${clientName(linked)} is archived. Restore them first, or choose someone else.`
    : linked?.erasureRequestedAt ? `${clientName(linked)}'s data is being deleted, so they can't be booked.`
    : null;
  const client = picked !== undefined ? picked : linkedProblem ? null : linked;
  const [clientMissing, setClientMissing] = useState(false);
  // Gone by itself when the client the way in named arrives after the button was pressed.
  const clientError = clientMissing && !client ? "Choose a client from the list, or add a new one" : null;
  const [addingClient, setAddingClient] = useState(false);

  const linkedArtist = artists.find((a) => a.id === link.artistId);
  const {
    register, control, handleSubmit, setValue, setError,
    formState: { errors, isDirty, isSubmitted },
  } = useForm<FormValues>({
    resolver: zodResolver(schema),
    // S04: the error summary takes the focus after a failed submit.
    shouldFocusError: false,
    defaultValues: {
      artistId:        linkedArtist?.id ?? (artists.length === 1 ? artists[0].id : ""),
      serviceId:       null,
      durationMinutes: DEFAULT_SESSION_LENGTH,
      scheduledAt:     "",
      description:     "",
      notes:           "",
    },
  });
  const [artistId, serviceId, chosenLength, scheduledAt] = useWatch({
    control, name: ["artistId", "serviceId", "durationMinutes", "scheduledAt"],
  });

  const artist = artists.find((a) => a.id === artistId) ?? null;
  const services = useMemo(() => (servicesQuery.data ?? []).filter((s) => s.isActive), [servicesQuery.data]);
  const service = services.find((s) => s.id === serviceId) ?? null;
  // A service sets the length, as the server does; without one it is chosen.
  const durationMinutes = service?.durationMinutes ?? chosenLength;

  const { data: hours } = useGetArtistScheduleQuery(artist?.id ?? skipToken);
  const noHours = hours !== undefined && !hours.schedule.some((day) => day.isAvailable);

  // Open times (C03): a preview, not a reservation. Choosing one fills the time field; the booking itself decides.
  const today = studioTz ? studioWallDate(new Date(), studioTz) : null;
  const [chosenRange, setChosenRange] = useState<WallDate | null>(null);
  const rangeStart = chosenRange ?? (today ? notBefore(link.date, today) : null);
  const slotsQuery = useGetAvailableSlotsQuery(
    artist && rangeStart ? { artistId: artist.id, ...slotRange(rangeStart), durationMinutes } : skipToken,
  );
  const pickedIso = scheduledAt ? studioWallInstant(scheduledAt, studioTz)?.toISOString() ?? null : null;
  const [takenIso, setTakenIso] = useState<string | null>(null);
  // The check from before says "available" for a time somebody has just taken.
  const wasJustTaken = takenIso !== null && takenIso === pickedIso;
  const slotCheck = useDebouncedSlotCheckArgs(artistId, false, scheduledAt, durationMinutes, studioTz);
  const { data: slotStatus, isFetching: checkingSlot } = useCheckSlotAvailabilityQuery(slotCheck ?? skipToken);

  // The rule the server applies: the most recently updated active one (CreateAppointmentCommand).
  const rule = (rulesQuery.data ?? []).filter((r) => r.isActive).reduce<DepositRuleResponse | null>(
    (latest, r) => (latest === null || r.updatedAt > latest.updatedAt ? r : latest), null);
  const deposit = estimateDeposit({
    packageCovered:  false,
    serviceDeposit:  service?.depositAmount ?? null,
    rule,
    artistChosen:    artist !== null,
    studioAssigns:   false,
    hourlyRate:      artist?.hourlyRate ?? null,
    durationMinutes,
  });
  const listsFailed = (servicesQuery.isError && !servicesQuery.isFetching) || (rulesQuery.isError && !rulesQuery.isFetching);

  // Counts the tries that ended with something to fix: the summary takes the focus once for each. A refusal by the server
  // has nothing in the summary, and must not take the focus later, while somebody types.
  const [attempt, setAttempt] = useState(0);
  const [refusal, setRefusal] = useState<string | null>(null);
  const [bookedId, setBookedId] = useState<string | null>(null);

  const errorItems: FormErrorItem[] = [
    ...extraErrorItem("clientId", "Client", clientError),
    ...rhfErrorItems(errors, [
      { name: "artistId", label: "Artist" },
      { name: "scheduledAt", label: "Date and time" },
      { name: "description", label: "What's it for?" },
      { name: "notes", label: "Notes" },
    ]),
  ];

  function showWhatIsMissing() {
    setClientMissing(client === null);
    setAttempt((n) => n + 1);
  }

  function refuseTime(message: string) {
    setError("scheduledAt", { message });
    setAttempt((n) => n + 1);
  }

  async function onSubmit(values: FormValues) {
    if (!client || !artist) return showWhatIsMissing();
    const at = checkStudioTime(values.scheduledAt, zone);
    if (!at.ok) return refuseTime(studioTimeProblem(at.reason, tooSoon));
    if (isTooSoon(at.instant)) return refuseTime(tooSoon);

    const result = await createAppointment({
      artistId:         artist.id,
      clientId:         client.id,
      date:             at.instant.toISOString(),
      durationMinutes,
      serviceId:        service?.id ?? null,
      // The server applies the studio's active rule itself.
      depositRuleId:    null,
      notes:            values.notes.trim() || null,
      tattooDescription: values.description.trim() || service?.name || "",
    });
    if (result.data) {
      toast.success(confirmation?.emailsClient ? `Booked. ${client.firstName} gets an email.` : "Booked.");
      setBookedId(result.data.id);
      return;
    }
    if (isSlotTaken(result.error)) {
      // Someone else was first. Everything entered stays, and the picker offers the nearest open times.
      setTakenIso(at.instant.toISOString());
      refuseTime("That time was just booked. Choose another time.");
      void slotsQuery.refetch();
      return;
    }
    const body = apiErrorBody(result.error);
    // Safe to say: the server answers the same booking a second time with the one that is there.
    setRefusal(typeof body?.status === "string"
      ? "Couldn't reach TattooOS. Check your connection and try again: the same time can't be booked twice."
      : body?.message ?? "The appointment couldn't be booked. Try again.");
  }

  // Drawn, not called after the answer: this render has no UnsavedChangesGuard any more, so nothing asks before leaving.
  if (bookedId) return <Navigate to={`/appointments/${bookedId}`} replace />;

  return (
    <>
      <form
        className="space-y-8"
        noValidate
        onSubmit={(e) => {
          setRefusal(null);
          void handleSubmit(onSubmit, showWhatIsMissing)(e);
        }}
      >
        <UnsavedChangesGuard when={(isDirty || picked !== undefined) && !saving} queryStartsAnew />
        <FormErrorSummary items={errorItems} attempt={attempt} />
        <p className="text-xs text-muted-foreground">Fields marked * are needed.</p>

        <Group title="Who">
          {linkedProblem && <p role="alert" className="text-sm text-destructive-text [overflow-wrap:anywhere]">{linkedProblem}</p>}
          <ClientPicker
            id="clientId"
            value={client}
            onChange={(next) => { setPicked(next); setClientMissing(false); }}
            onNewClient={() => setAddingClient(true)}
            error={clientError}
          />
          {ownCalendar ? (
            <div className="space-y-1.5">
              <p className="text-xs font-medium text-muted-foreground">Artist</p>
              <p className="text-sm">With you</p>
            </div>
          ) : artists.length > 1 && (
            <div className="space-y-1.5">
              <FieldLabel htmlFor="artistId" required>Artist</FieldLabel>
              <Controller
                control={control}
                name="artistId"
                render={({ field }) => (
                  <Select value={field.value} onValueChange={field.onChange}>
                    <SelectTrigger
                      id="artistId"
                      aria-invalid={errors.artistId ? true : undefined}
                      aria-describedby={errors.artistId ? "artistId-error" : undefined}
                    >
                      <SelectValue placeholder="Choose an artist" />
                    </SelectTrigger>
                    <SelectContent>
                      {artists.map((a) => (
                        <SelectItem key={a.id} value={a.id}>{a.firstName} {a.lastName}</SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                )}
              />
              {errors.artistId && <FieldError id="artistId-error">{errors.artistId.message}</FieldError>}
            </div>
          )}
        </Group>

        <Group title="When">
          {listsFailed && (
            <div role="alert" className="flex flex-wrap items-center gap-2">
              <p className="text-sm text-destructive-text">Couldn&apos;t load your services and deposit rule.</p>
              <Button
                type="button" variant="outline" size="sm" className="gap-1.5"
                onClick={() => {
                  if (servicesQuery.isError) void servicesQuery.refetch();
                  if (rulesQuery.isError) void rulesQuery.refetch();
                }}
              >
                <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
                Try again
              </Button>
            </div>
          )}
          {services.length > 0 && (
            <ServiceChoiceSelect
              services={services}
              choice={{ serviceId, custom: serviceId === null }}
              requireChoice={false}
              error={null}
              onChange={(choice) => setValue("serviceId", choice.serviceId, { shouldDirty: true, shouldValidate: isSubmitted })}
            />
          )}
          {service ? (
            <div className="space-y-1.5">
              <p className="text-xs font-medium text-muted-foreground">Session length</p>
              <p className="text-sm">{describeSessionLength(service.durationMinutes, service.name)}</p>
            </div>
          ) : (
            <div className="space-y-1.5">
              <FieldLabel htmlFor="durationMinutes" required>Session length</FieldLabel>
              <Controller
                control={control}
                name="durationMinutes"
                render={({ field }) => (
                  <Select value={String(field.value)} onValueChange={(v) => field.onChange(Number(v))}>
                    <SelectTrigger id="durationMinutes"><SelectValue /></SelectTrigger>
                    <SelectContent>
                      {SESSION_LENGTH_OPTIONS.map(({ value, label }) => (
                        <SelectItem key={value} value={String(value)}>{label}</SelectItem>
                      ))}
                    </SelectContent>
                  </Select>
                )}
              />
            </div>
          )}

          {artist && noHours && (
            <p className="rounded-md border border-warning-text/30 bg-warning-text/10 p-3 text-sm" data-testid="no-hours">
              {ownCalendar ? "You have no working hours yet" : `${artist.firstName} has no working hours yet`}, so no time can be
              booked.{" "}
              <Link
                to={ownCalendar ? "/schedule/availability" : `/artists/${artist.id}?tab=hours`}
                className="font-medium text-link underline underline-offset-4"
              >
                Set {ownCalendar ? "your" : "their"} hours
              </Link>
            </p>
          )}
          <SlotPicker
            id="staff-slots"
            zone={zone}
            today={today}
            rangeStart={rangeStart}
            onRangeStart={setChosenRange}
            query={artist && rangeStart ? slotsQuery : null}
            waitingFor={zone.status === "error"
              ? "Open times need the studio's time zone, which couldn't be loaded."
              : zone.status === "loading" ? "Loading the studio's time zone…" : "Choose an artist to see open times."}
            selectedIso={pickedIso}
            onPick={(iso) => {
              if (studioTz) setValue("scheduledAt", toStudioInputValue(new Date(iso), studioTz), { shouldValidate: true, shouldDirty: true });
            }}
            takenIso={wasJustTaken ? takenIso : null}
            nothingOpen={ownCalendar
              ? "No open times in the next 60 days. Check your working hours and time off."
              : "No open times in the next 60 days. Check this artist's working hours and time off, or choose another artist."}
          />
          <div className="space-y-1.5">
            <FieldLabel htmlFor="scheduledAt" required>Date and time</FieldLabel>
            <Input
              id="scheduledAt"
              type="datetime-local"
              min={studioTz ? toStudioInputValue(new Date(), studioTz) : undefined}
              aria-invalid={errors.scheduledAt ? true : undefined}
              aria-describedby={`scheduledAt-hint scheduledAt-note${errors.scheduledAt ? " scheduledAt-error" : ""}`}
              {...register("scheduledAt")}
            />
            <p id="scheduledAt-hint" className="text-xs text-muted-foreground">{studioTimesHint(studio?.city)}</p>
            <StudioDateTimeNote id="scheduledAt-note" zone={zone} value={scheduledAt} onRetry={retryZone} />
            {errors.scheduledAt && <FieldError id="scheduledAt-error">{errors.scheduledAt.message}</FieldError>}
          </div>
          {/* Always mounted: it holds the live region that announces the result (S06). */}
          <SlotAvailabilityIndicator
            checking={slotCheck !== null && checkingSlot && !wasJustTaken}
            status={slotCheck !== null && !wasJustTaken ? slotStatus : undefined}
          />
        </Group>

        <Group title="What">
          <div className="space-y-1.5">
            <FieldLabel htmlFor="description" required={!service}>What&apos;s it for?</FieldLabel>
            <Textarea
              id="description"
              rows={3}
              aria-invalid={errors.description ? true : undefined}
              aria-describedby={`description-hint${errors.description ? " description-error" : ""}`}
              {...register("description")}
            />
            <p id="description-hint" className="text-xs text-muted-foreground">
              {service
                ? `Optional. If you leave it empty, "${service.name}" stands on the appointment.`
                : "A few words, for example the motif and where it goes."}
            </p>
            {errors.description && <FieldError id="description-error">{errors.description.message}</FieldError>}
          </div>
          <div className="space-y-1.5">
            <FieldLabel htmlFor="notes">Notes</FieldLabel>
            <Textarea
              id="notes"
              rows={2}
              aria-invalid={errors.notes ? true : undefined}
              aria-describedby={`notes-hint${errors.notes ? " notes-error" : ""}`}
              {...register("notes")}
            />
            <p id="notes-hint" className="text-xs text-muted-foreground">
              Optional. Notes can be part of an email, so health details (conditions, allergies, medications) don&apos;t
              belong here.
            </p>
            {errors.notes && <FieldError id="notes-error">{errors.notes.message}</FieldError>}
          </div>
        </Group>

        <Group title="Check and book">
          <dl className="divide-y divide-border/30 rounded-md border border-border/40 bg-muted/20" data-testid="staff-booking-review">
            <Row label="Client">{client ? clientName(client) : "Not chosen yet"}</Row>
            <Row label="Artist">{ownCalendar ? "You" : artist ? `${artist.firstName} ${artist.lastName}` : "Not chosen yet"}</Row>
            <Row label="Date and time">
              {pickedIso ? `${formatStudioTime(pickedIso, REVIEW_TIME, zone)} (studio time)` : "Not chosen yet"}
            </Row>
            <Row label="Session length">{describeSessionLength(durationMinutes, service?.name ?? null)}</Row>
            <Row label="Deposit">
              {rulesQuery.data && servicesQuery.data ? (
                <DepositReviewValue
                  estimate={deposit}
                  currency={studio?.currency}
                  studio={{ countryCode: studio?.countryCode, currency: studio?.currency }}
                  discountPending={false}
                  staff
                />
              ) : listsFailed ? "Couldn't be loaded. It's worked out when you book." : "…"}
            </Row>
          </dl>
          {client && confirmation && (
            <p className="text-sm text-muted-foreground [overflow-wrap:anywhere]" data-testid="who-is-told">
              {confirmation.emailsClient
                ? `${client.firstName} gets an email with the time.`
                : `Your studio's confirmation emails are switched off, so ${client.firstName} gets none. Tell them the time yourself.`}
            </p>
          )}
          {refusal && <p role="alert" className="text-sm text-destructive-text [overflow-wrap:anywhere]">{refusal}</p>}
          <Button type="submit" wrapLabel className="min-h-11 w-full" loading={saving}>
            {saving ? "Booking…" : "Book appointment"}
          </Button>
        </Group>
      </form>

      {/* Beside the form, not in it: see NewClientDialog. */}
      <NewClientDialog
        open={addingClient}
        onOpenChange={setAddingClient}
        defaultArtistId={artist?.id}
        onCreated={(created) => { setPicked(created); setClientMissing(false); }}
      />
    </>
  );
}

const tooSoon = `Choose a time at least ${MINIMUM_LEAD_MINUTES} minutes from now`;

function isTooSoon(instant: Date): boolean {
  return instant.getTime() < Date.now() + MINIMUM_LEAD_MINUTES * 60_000;
}

/** The day a way in asked for, unless it is over. */
function notBefore(day: WallDate | undefined, today: WallDate): WallDate {
  if (!day) return today;
  return Date.UTC(day.year, day.month - 1, day.day) < Date.UTC(today.year, today.month - 1, today.day) ? today : day;
}

function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="space-y-4">
      <h2 className="text-base font-semibold tracking-tight">{title}</h2>
      {children}
    </section>
  );
}

function FieldError({ id, children }: { id: string; children: ReactNode }) {
  return <p id={id} className="text-xs text-destructive-text" role="alert">{children}</p>;
}

function Row({ label, children }: { label: string; children: ReactNode }) {
  return (
    // The label stands above its value where the two don't fit side by side (a phone with large text).
    <div className="flex flex-wrap gap-x-3 px-3 py-2">
      <dt className="w-28 shrink-0 text-xs leading-5 text-muted-foreground">{label}</dt>
      <dd className="min-w-[min(12rem,100%)] flex-1 text-sm [overflow-wrap:anywhere]">{children}</dd>
    </div>
  );
}
