import { useState } from "react";
import { useNavigate, useParams, Link } from "react-router-dom";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { toast } from "sonner";
import { ArrowLeft, Archive, ArchiveRestore, Calendar, CalendarPlus, ChevronRight, Mail, Pencil, Phone, Loader2, MapPin, Send, UserRound } from "lucide-react";
import { Avatar, AvatarFallback } from "@/shared/components/ui/avatar";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Textarea } from "@/shared/components/ui/textarea";
import { Tabs, TabsContent, TabsList, TabsTrigger } from "@/shared/components/ui/tabs";
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel,
  AlertDialogContent, AlertDialogDescription, AlertDialogFooter,
  AlertDialogHeader, AlertDialogTitle,
} from "@/shared/components/ui/alert-dialog";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/shared/components/ui/select";
import { ImageWithFallback } from "@/shared/components/ImageWithFallback";
import { cn } from "@/shared/utils/cn";
import { usePermission } from "@/shared/hooks/usePermission";
import { Role } from "@/shared/types/roles";
import {
  useGetClientByIdQuery,
  useGetClientProfileQuery,
  useUpsertClientProfileMutation,
  useUpdateBodyMapMutation,
  useUpdateClientArtistMutation,
  useArchiveClientMutation,
  useRestoreClientMutation,
} from "../clientsApi";
import { useGetAppointmentsQuery } from "@/features/appointments/appointmentsApi";
import { staffBookingPath } from "@/features/appointments/staffBookingLink";
import { useGetIntakeFormsQuery } from "@/features/forms/intakeFormsApi";
import { useGetConsentFormsQuery } from "@/features/forms/consentFormsApi";
import { useGetArtistsQuery } from "@/features/artists/artistsApi";
import { AppointmentStatusBadge } from "@/features/appointments/components/AppointmentStatusBadge";
import { BodyMap } from "./BodyMap";
import { ClientNotes } from "./ClientNotes";
import { TattooHistorySection } from "./TattooHistorySection";
import { ReminderDialog } from "@/features/reminders/components/ReminderDialog";
import { useGetPortableProfileQuery } from "../clientsApi";
import { EraseClientDataSection } from "./EraseClientDataSection";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { formatDateOnly } from "@/shared/utils/studioDay";

const profileSchema = z.object({
  dateOfBirth:  z.string().optional(),
  medicalNotes: z.string().max(4000, "Max 4000 characters").optional(),
  allergies:    z.string().max(1000, "Max 1000 characters").optional(),
});

type ProfileFormValues = z.infer<typeof profileSchema>;

function getInitials(firstName: string, lastName: string): string {
  return `${firstName?.[0] ?? ""}${lastName?.[0] ?? ""}`.toUpperCase();
}

/** RUN13: shown to an artist instead of a client's health details and forms when the client isn't theirs. */
const HEALTH_HIDDEN_TEXT =
  "Health details and forms are shown to the client's artist and the studio owner.";

function HealthHiddenNotice() {
  return (
    <p className="text-sm text-muted-foreground text-center py-4" data-testid="health-hidden">
      {HEALTH_HIDDEN_TEXT}
    </p>
  );
}

function formatDate(iso: string): string {
  return new Date(iso).toLocaleDateString("en-GB", {
    day: "numeric", month: "short", year: "numeric",
  });
}

/**
 * The page's own row under the shell's header, in the loading state too. It wraps where its buttons don't fit beside
 * "Clients" (under 32rem, measured in Chromium), and there it lets go of the top (`top-0`, because `relative` would move it down by the shell's height). The
 * page root must be a size container (`@container`).
 */
const HEADER: string =
  "flex flex-wrap items-center justify-between gap-2 border-b bg-background px-6 py-3 sticky top-[var(--shell-top,0px)] z-10 " +
  "short-viewport:relative @max-[32rem]:relative @max-[32rem]:top-0";

export function ClientDetailPage() {
  const { id } = useParams<{ id: string }>();
  const navigate = useNavigate();
  const canEdit = usePermission(Role.Artist);
  const isOwner = usePermission(Role.Owner);
  // Appointment dates are on the studio's calendar (S01): pending until the zone loads, never the browser's.
  const { zone } = useStudioZone();

  const {
    data: client,
    isLoading: clientLoading,
    isUninitialized: clientUninitialized,
    isError: clientError,
  } = useGetClientByIdQuery(id!);

  const { data: artists } = useGetArtistsQuery(undefined, { skip: !isOwner });
  const [updateClientArtist, { isLoading: isReassigning }] = useUpdateClientArtistMutation();

  async function handleArtistChange(value: string) {
    if (!id) return;
    const result = await updateClientArtist({
      clientId: id,
      body: { artistId: value === "unassigned" ? null : value },
    });
    if ("error" in result) {
      toast.error("Failed to update assigned artist.");
      return;
    }
    toast.success("Assigned artist updated.");
  }

  const {
    data: profile,
    isLoading: profileLoading,
    isUninitialized: profileUninitialized,
    isError: profileIsError,
    error: profileError,
  } = useGetClientProfileQuery(id!, { skip: !id });

  // RUN13: an artist sees the health details and forms of their own clients only (assigned to them, or with a
  // booking with them). For anyone else's the API answers 404: that is this state, not a failure. "No profile
  // yet" stays a 200 with no body, so the two never look alike.
  const healthHidden =
    profileIsError &&
    typeof profileError === "object" &&
    profileError !== null &&
    "status" in profileError &&
    profileError.status === 404;
  const profileFailed = profileIsError && !healthHidden;

  const profileNotFound =
    !profileLoading && !profileUninitialized && !profileIsError && !profile;

  const [upsertProfile,  { isLoading: isSaving }]    = useUpsertClientProfileMutation();
  const [updateBodyMap, { isLoading: isSavingMap }] = useUpdateBodyMapMutation();

  const { data: portableProfile } = useGetPortableProfileQuery(client?.userId ?? "", {
    skip: !client?.userId,
  });

  const { data: allAppointments = [], isLoading: appsLoading } =
    useGetAppointmentsQuery({}, { skip: !id });
  const clientAppointments = allAppointments.filter((a) => a.clientId === id);

  const { data: intakeForms = [], isLoading: intakeLoading } =
    useGetIntakeFormsQuery({ clientId: id! }, { skip: !id });

  const { data: consentForms = [], isLoading: consentLoading } =
    useGetConsentFormsQuery({ clientId: id! }, { skip: !id });

  const [isEditing,    setIsEditing]    = useState(false);
  const [bodyMapMode,  setBodyMapMode]  = useState<"view" | "edit">("view");
  const [bodyMapDraft, setBodyMapDraft] = useState<string[]>([]);
  const [reminderDialogOpen, setReminderDialogOpen] = useState(false);
  const [archiveConfirmOpen, setArchiveConfirmOpen] = useState(false);
  const [restoreConfirmOpen, setRestoreConfirmOpen] = useState(false);
  const [archiveClient, { isLoading: isArchiving }] = useArchiveClientMutation();
  const [restoreClient, { isLoading: isRestoring }] = useRestoreClientMutation();

  async function handleArchive() {
    if (!id) return;
    const result = await archiveClient(id);
    if ("error" in result) {
      toast.error("Couldn't archive this client. Please try again.");
    } else {
      toast.success("Client archived.");
    }
    setArchiveConfirmOpen(false);
  }

  async function handleRestore() {
    if (!id) return;
    const result = await restoreClient(id);
    if ("error" in result) {
      toast.error("Couldn't restore this client. Please try again.");
    } else {
      toast.success("Client restored.");
    }
    setRestoreConfirmOpen(false);
  }

  const { register, handleSubmit, formState: { errors }, reset } =
    useForm<ProfileFormValues>({ resolver: zodResolver(profileSchema) });

  function startEdit() {
    reset({
      dateOfBirth:  profile?.dateOfBirth  ?? "",
      medicalNotes: profile?.medicalNotes ?? "",
      allergies:    profile?.allergies    ?? "",
    });
    setIsEditing(true);
  }

  async function onSave(values: ProfileFormValues) {
    if (!id) return;
    const result = await upsertProfile({
      clientId: id,
      body: {
        dateOfBirth:  values.dateOfBirth?.trim()  || null,
        medicalNotes: values.medicalNotes?.trim() || null,
        allergies:    values.allergies?.trim()    || null,
      },
    });
    if ("error" in result) {
      toast.error("Failed to save profile.");
      return;
    }
    toast.success("Profile saved.");
    setIsEditing(false);
  }

  function startBodyMapEdit() {
    setBodyMapDraft(profile?.bodyMapLocations ?? []);
    setBodyMapMode("edit");
  }

  async function saveBodyMap() {
    if (!id) return;
    const result = await updateBodyMap({ clientId: id, locations: bodyMapDraft });
    if ("error" in result) {
      toast.error("Failed to save body map.");
      return;
    }
    toast.success("Body map saved.");
    setBodyMapMode("view");
  }

  if (clientLoading || clientUninitialized || profileLoading || profileUninitialized) {
    return (
      <div role="status" className="@container min-h-page bg-background" aria-label="Loading client">
        <header className={HEADER}>
          <Skeleton className="h-8 w-24" />
        </header>
        <main className="max-w-2xl mx-auto px-4 py-8 space-y-6">
          <div className="flex items-center gap-4 p-6">
            <Skeleton className="h-14 w-14 rounded-full" />
            <div className="space-y-1.5">
              <Skeleton className="h-5 w-36" />
              <Skeleton className="h-4 w-24" />
            </div>
          </div>
          <Skeleton className="h-9 w-full" />
          <div className="space-y-3">
            {Array.from({ length: 4 }).map((_, i) => (
              <Skeleton key={i} className="h-12 w-full rounded-lg" />
            ))}
          </div>
        </main>
      </div>
    );
  }

  if (clientError || !client) {
    return (
      <div className="min-h-page bg-background flex flex-col items-center justify-center gap-4">
        <p className="text-sm text-destructive-text">Client not found.</p>
        <Button variant="ghost" size="sm" onClick={() => navigate("/clients")}>
          <ArrowLeft className="h-4 w-4 mr-1" />
          Back to Clients
        </Button>
      </div>
    );
  }

  return (
    <div className="@container min-h-page bg-background">
      <header className={HEADER}>
        <Button
          variant="ghost"
          size="sm"
          onClick={() => navigate("/clients")}
          className="gap-1.5"
        >
          <ArrowLeft className="h-4 w-4" />
          Clients
        </Button>

        {canEdit && !isEditing && (
          <div className="flex flex-wrap items-center gap-2">
            {/* The server books neither an archived client nor one whose data is being deleted. */}
            {!client.archivedAt && !client.erasureRequestedAt && (
              <SubscriptionGatedButton
                variant="outline"
                size="sm"
                wrapLabel
                onClick={() => navigate(staffBookingPath({ clientId: client.id }))}
                className="gap-1.5"
              >
                <CalendarPlus className="h-3.5 w-3.5" aria-hidden="true" />
                Book
              </SubscriptionGatedButton>
            )}
            <SubscriptionGatedButton
              variant="outline"
              size="sm"
              wrapLabel
              onClick={() => setReminderDialogOpen(true)}
              className="gap-1.5"
            >
              <Send className="h-3.5 w-3.5" />
              Send Reminder
            </SubscriptionGatedButton>
            {!healthHidden && !profileFailed && (
              <SubscriptionGatedButton variant="outline" size="sm" wrapLabel onClick={startEdit} className="gap-1.5">
                <Pencil className="h-3.5 w-3.5" />
                {profileNotFound ? "Add Profile" : "Edit Profile"}
              </SubscriptionGatedButton>
            )}
          </div>
        )}

        {isEditing && (
          <Button
            variant="ghost"
            size="sm"
            onClick={() => setIsEditing(false)}
            disabled={isSaving}
          >
            Cancel
          </Button>
        )}
      </header>

      <main className="max-w-2xl mx-auto px-4 py-8 space-y-6">
        {/* Client identity — always read-only */}
        <div className="flex items-center gap-4">
          <Avatar className="h-14 w-14 text-base">
            <AvatarFallback>{getInitials(client.firstName, client.lastName)}</AvatarFallback>
          </Avatar>
          <div className="min-w-0">
            <h1 className="text-lg font-semibold leading-tight [overflow-wrap:anywhere]">
              {client.firstName} {client.lastName}
            </h1>
          </div>
        </div>

        <Card>
          <CardContent className="p-4 space-y-3">
            <div className="flex items-center gap-2 text-sm">
              <Mail className="h-4 w-4 shrink-0 text-muted-foreground" />
              <span className="min-w-0 [overflow-wrap:anywhere]">{client.email}</span>
            </div>
            {client.phone && (
              <div className="flex items-center gap-2 text-sm">
                <Phone className="h-4 w-4 shrink-0 text-muted-foreground" />
                <span className="min-w-0 [overflow-wrap:anywhere]">{client.phone}</span>
              </div>
            )}
            <div className="flex items-center gap-2 text-xs text-muted-foreground pt-1 border-t">
              <Calendar className="h-3.5 w-3.5 shrink-0" />
              <span>Client since {formatDate(client.createdAt)}</span>
            </div>
            <div className="flex items-center gap-2 text-sm">
              <UserRound className="h-4 w-4 shrink-0 text-muted-foreground" />
              {isOwner ? (
                <Select
                  value={client.artistId ?? "unassigned"}
                  onValueChange={handleArtistChange}
                  disabled={isReassigning}
                >
                  <SelectTrigger
                    aria-label="Assigned artist"
                    className="h-7 w-auto min-w-0 gap-1.5 border-none px-0 text-left shadow-none text-sm"
                  >
                    <SelectValue placeholder="Unassigned" />
                  </SelectTrigger>
                  <SelectContent>
                    <SelectItem value="unassigned">Unassigned</SelectItem>
                    {artists?.map((a) => (
                      <SelectItem key={a.id} value={a.id}>
                        {a.firstName} {a.lastName}
                      </SelectItem>
                    ))}
                  </SelectContent>
                </Select>
              ) : (
                <span className="min-w-0 [overflow-wrap:anywhere]">{client.artistName ?? "Unassigned"}</span>
              )}
            </div>
          </CardContent>
        </Card>

        {isEditing ? (
          <form onSubmit={handleSubmit(onSave)} className="space-y-5">
            <h2 className="text-base font-semibold">
              {profileNotFound ? "Add Profile" : "Edit Profile"}
            </h2>

            <div className="space-y-1.5">
              <Label htmlFor="dateOfBirth">Date of birth (optional)</Label>
              <Input
                id="dateOfBirth"
                type="date"
                {...register("dateOfBirth")}
                className={cn(errors.dateOfBirth && "border-destructive-text")}
              />
              {errors.dateOfBirth && (
                <p className="text-xs text-destructive-text">{errors.dateOfBirth.message}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="allergies">Allergies (optional)</Label>
              <Input
                id="allergies"
                placeholder="e.g. latex, nickel"
                {...register("allergies")}
                className={cn(errors.allergies && "border-destructive-text")}
              />
              {errors.allergies && (
                <p className="text-xs text-destructive-text">{errors.allergies.message}</p>
              )}
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="medicalNotes">Medical notes (optional)</Label>
              <Textarea
                id="medicalNotes"
                rows={4}
                placeholder="e.g. blood thinners, skin conditions"
                {...register("medicalNotes")}
                className={cn("resize-none", errors.medicalNotes && "border-destructive-text")}
              />
              {errors.medicalNotes && (
                <p className="text-xs text-destructive-text">{errors.medicalNotes.message}</p>
              )}
            </div>

            <SubscriptionGatedButton type="submit" className="w-full" disabled={isSaving}>
              {isSaving ? (
                <>
                  <Loader2 className="h-4 w-4 animate-spin" />
                  Saving…
                </>
              ) : (
                "Save Profile"
              )}
            </SubscriptionGatedButton>
          </form>
        ) : (
          <Tabs defaultValue="profile">
            <TabsList className="h-auto w-full flex-wrap">
              <TabsTrigger value="profile"  className="flex-1">Profile</TabsTrigger>
              <TabsTrigger value="tattoos"  className="flex-1">Tattoo History</TabsTrigger>
              {portableProfile && (
                <TabsTrigger value="cross-studio" className="flex-1">Cross-Studio</TabsTrigger>
              )}
              <TabsTrigger value="forms"    className="flex-1">Forms</TabsTrigger>
              <TabsTrigger value="appointments" className="flex-1">Appointments</TabsTrigger>
            </TabsList>

            {/* Profile tab */}
            <TabsContent value="profile" className="mt-4 space-y-4">
              {healthHidden ? (
                <HealthHiddenNotice />
              ) : profileFailed ? (
                <p role="alert" className="text-sm text-destructive text-center py-4">
                  Couldn&apos;t load health details. Try again later.
                </p>
              ) : profileNotFound ? (
                <p className="text-sm text-muted-foreground text-center py-4">
                  No profile information yet.
                </p>
              ) : (
                <Card>
                  <CardContent className="p-4 space-y-3">
                    <h2 className="text-sm font-medium">Health &amp; Profile</h2>
                    {profile?.dateOfBirth && (
                      <div className="space-y-0.5">
                        <p className="text-xs text-muted-foreground">Date of birth</p>
                        <p className="text-sm">{profile.dateOfBirth}</p>
                      </div>
                    )}
                    {profile?.allergies && (
                      <div className="space-y-0.5">
                        <p className="text-xs text-muted-foreground">Allergies</p>
                        <p className="text-sm whitespace-pre-wrap">{profile.allergies}</p>
                      </div>
                    )}
                    {profile?.medicalNotes && (
                      <div className="space-y-0.5">
                        <p className="text-xs text-muted-foreground">Medical notes</p>
                        <p className="text-sm whitespace-pre-wrap">{profile.medicalNotes}</p>
                      </div>
                    )}
                    {!profile?.dateOfBirth && !profile?.allergies && !profile?.medicalNotes && (
                      <p className="text-sm text-muted-foreground">No details recorded.</p>
                    )}
                  </CardContent>
                </Card>
              )}

              {!profileNotFound && !healthHidden && !profileFailed && (
                <Card>
                  <CardContent className="p-4 space-y-3">
                    <div className="flex items-center justify-between">
                      <div className="flex items-center gap-1.5">
                        <MapPin className="h-4 w-4 text-muted-foreground" />
                        <h2 className="text-sm font-medium">Body Map</h2>
                      </div>
                      {canEdit && bodyMapMode === "view" && (
                        <SubscriptionGatedButton
                          variant="ghost"
                          size="sm"
                          onClick={startBodyMapEdit}
                          className="h-7 gap-1 text-xs px-2"
                          data-testid="edit-body-map"
                        >
                          <Pencil className="h-3 w-3" />
                          Edit
                        </SubscriptionGatedButton>
                      )}
                      {bodyMapMode === "edit" && (
                        <div className="flex items-center gap-1.5">
                          <Button
                            variant="ghost"
                            size="sm"
                            onClick={() => setBodyMapMode("view")}
                            disabled={isSavingMap}
                            className="h-7 text-xs px-2"
                          >
                            Cancel
                          </Button>
                          <SubscriptionGatedButton
                            size="sm"
                            onClick={saveBodyMap}
                            disabled={isSavingMap}
                            className="h-7 text-xs px-3"
                          >
                            {isSavingMap ? (
                              <Loader2 className="h-3 w-3 animate-spin" />
                            ) : (
                              "Save"
                            )}
                          </SubscriptionGatedButton>
                        </div>
                      )}
                    </div>

                    <BodyMap
                      locations={bodyMapMode === "edit" ? bodyMapDraft : (profile?.bodyMapLocations ?? [])}
                      readOnly={bodyMapMode === "view"}
                      onChange={bodyMapMode === "edit" ? setBodyMapDraft : undefined}
                      legend="Body map areas"
                      legendHidden
                      perspective="client"
                    />
                  </CardContent>
                </Card>
              )}

              {canEdit && (
                <Card>
                  <CardContent className="p-4 space-y-3">
                    <h2 className="text-sm font-medium">Team notes</h2>
                    <ClientNotes clientId={id!} canAdd={!client.erasureRequestedAt} />
                  </CardContent>
                </Card>
              )}
            </TabsContent>

            {/* Tattoo History tab */}
            <TabsContent value="tattoos" className="mt-4">
              <TattooHistorySection clientId={id!} />
            </TabsContent>

            {/* Cross-Studio History tab */}
            {portableProfile && (
              <TabsContent value="cross-studio" className="mt-4 space-y-4">
                <p className="text-xs text-muted-foreground">
                  Tattoo history shared by this client from other studios on TattooOS.
                </p>
                {portableProfile.tattooHistory.length === 0 ? (
                  <p className="text-sm text-muted-foreground text-center py-4">
                    No cross-studio history available.
                  </p>
                ) : (
                  portableProfile.tattooHistory.map((record, i) => (
                    <Card key={i}>
                      <CardContent className="p-4 space-y-2">
                        <div className="flex items-center justify-between">
                          <p className="text-sm font-medium">{record.bodyLocation}</p>
                          <p className="text-xs text-muted-foreground">
                            {formatDateOnly(record.completedAt, { day: "numeric", month: "short", year: "numeric" })}
                          </p>
                        </div>
                        <p className="text-xs text-muted-foreground">
                          by {record.artistFirstName} · {record.description}
                        </p>
                        {record.photoUrls.length > 0 && (
                          <ImageWithFallback
                            src={record.photoUrls[0]}
                            alt="Tattoo"
                            className="w-full rounded-md object-cover max-h-48"
                          />
                        )}
                      </CardContent>
                    </Card>
                  ))
                )}
              </TabsContent>
            )}

            {/* Forms tab */}
            <TabsContent value="forms" className="mt-4 space-y-4">
              {healthHidden ? (
                <HealthHiddenNotice />
              ) : (
                <>
                  {/* Intake forms */}
                  <div className="space-y-2">
                    <h3 className="text-sm font-medium">Intake Forms</h3>
                    {intakeLoading && <Skeleton className="h-14 w-full" />}
                    {!intakeLoading && intakeForms.length === 0 && (
                      <p className="text-xs text-muted-foreground py-2">No intake forms.</p>
                    )}
                    {!intakeLoading && intakeForms.map((form) => (
                      <Link
                        key={form.id}
                        to={`/forms/intake/${form.id}`}
                        className="block focus:outline-hidden focus-visible:ring-2 focus-visible:ring-ring rounded-lg"
                      >
                        <Card className="hover:bg-muted/40 transition-colors">
                          <CardContent className="p-3 flex items-center justify-between gap-3">
                            <p className="text-sm">{formatDate(form.submittedAt ?? form.createdAt)}</p>
                            <ChevronRight className="h-4 w-4 text-muted-foreground" />
                          </CardContent>
                        </Card>
                      </Link>
                    ))}
                  </div>

                  {/* Consent forms */}
                  <div className="space-y-2">
                    <h3 className="text-sm font-medium">Consent Forms</h3>
                    {consentLoading && <Skeleton className="h-14 w-full" />}
                    {!consentLoading && consentForms.length === 0 && (
                      <p className="text-xs text-muted-foreground py-2">No consent forms.</p>
                    )}
                    {!consentLoading && consentForms.map((form) => (
                      <Link
                        key={form.id}
                        to={`/forms/consent/${form.id}`}
                        className="block focus:outline-hidden focus-visible:ring-2 focus-visible:ring-ring rounded-lg"
                      >
                        <Card className="hover:bg-muted/40 transition-colors">
                          <CardContent className="p-3 flex items-center justify-between gap-3">
                            <p className="text-sm">{formatDate(form.signedAt ?? form.createdAt)}</p>
                            <ChevronRight className="h-4 w-4 text-muted-foreground" />
                          </CardContent>
                        </Card>
                      </Link>
                    ))}
                  </div>
                </>
              )}
            </TabsContent>

            {/* Appointments tab */}
            <TabsContent value="appointments" className="mt-4 space-y-2">
              {appsLoading && (
                <div className="space-y-2">
                  {[1, 2, 3].map((i) => <Skeleton key={i} className="h-16 w-full" />)}
                </div>
              )}
              {!appsLoading && clientAppointments.length === 0 && (
                <p className="text-sm text-muted-foreground text-center py-8">
                  No appointments found.
                </p>
              )}
              {!appsLoading && clientAppointments.map((appt) => (
                <Link
                  key={appt.id}
                  to={`/appointments/${appt.id}`}
                  className="block focus:outline-hidden focus-visible:ring-2 focus-visible:ring-ring rounded-lg"
                >
                  <Card className="hover:bg-muted/40 transition-colors">
                    <CardContent className="p-3 flex items-center justify-between gap-3">
                      <div className="space-y-1 min-w-0">
                        <p className="text-sm font-medium">{formatStudioTime(appt.date, { day: "numeric", month: "short", year: "numeric" }, zone)}</p>
                        <p className="text-xs text-muted-foreground">
                          {appt.durationMinutes} min
                        </p>
                      </div>
                      <div className="flex items-center gap-2 shrink-0">
                        <AppointmentStatusBadge status={appt.status} />
                        <ChevronRight className="h-4 w-4 text-muted-foreground" />
                      </div>
                    </CardContent>
                  </Card>
                </Link>
              ))}
            </TabsContent>
          </Tabs>
        )}

        {canEdit && !isEditing && (
          <Card>
            <CardContent className="flex flex-wrap items-center justify-between gap-3 p-4">
              <div className="min-w-[min(9rem,100%)] grow basis-0 space-y-0.5">
                <h3 className="text-sm font-medium">
                  {client.archivedAt ? "Client archived" : "Archive this client"}
                </h3>
                <p className="text-xs text-muted-foreground">
                  {client.archivedAt
                    ? "Removed from your active client list. Their records are untouched — restore any time."
                    : "Removes them from your active client list without deleting anything. Reversible any time."}
                </p>
              </div>
              {client.archivedAt ? (
                <SubscriptionGatedButton
                  variant="secondary"
                  size="sm"
                  className="gap-1.5 shrink-0"
                  onClick={() => setRestoreConfirmOpen(true)}
                >
                  <ArchiveRestore className="h-3.5 w-3.5" />
                  Restore
                </SubscriptionGatedButton>
              ) : (
                <SubscriptionGatedButton
                  variant="secondary"
                  size="sm"
                  className="gap-1.5 shrink-0"
                  onClick={() => setArchiveConfirmOpen(true)}
                >
                  <Archive className="h-3.5 w-3.5" />
                  Archive
                </SubscriptionGatedButton>
              )}
            </CardContent>
          </Card>
        )}

        {isOwner && !isEditing && (
          <EraseClientDataSection
            clientId={id!}
            clientName={`${client.firstName} ${client.lastName}`}
            erasureRequestedAt={client.erasureRequestedAt}
          />
        )}
      </main>

      <ReminderDialog
        clientId={id}
        artistId={client.artistId ?? undefined}
        open={reminderDialogOpen}
        onOpenChange={setReminderDialogOpen}
      />

      <AlertDialog open={archiveConfirmOpen} onOpenChange={setArchiveConfirmOpen}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Archive {client.firstName} {client.lastName}?</AlertDialogTitle>
            <AlertDialogDescription>
              They&apos;ll be removed from your active client list. Their appointments, payments,
              and consent records stay exactly as they are, and you can restore them any time.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={isArchiving}>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={handleArchive} disabled={isArchiving}>
              Archive
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>

      <AlertDialog open={restoreConfirmOpen} onOpenChange={setRestoreConfirmOpen}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>Restore {client.firstName} {client.lastName}?</AlertDialogTitle>
            <AlertDialogDescription>
              They&apos;ll reappear in your active client list.
            </AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={isRestoring}>Cancel</AlertDialogCancel>
            <AlertDialogAction onClick={handleRestore} disabled={isRestoring}>
              Restore
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  );
}
