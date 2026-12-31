import { useEffect, useState } from "react";
import { useForm, Controller } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { toast } from "sonner";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import {
  Select,
  SelectContent,
  SelectItem,
  SelectTrigger,
  SelectValue,
} from "@/shared/components/ui/select";
import { cn } from "@/shared/utils/cn";
import { apiErrorBody } from "@/shared/utils/apiError";
import { usePermission } from "@/shared/hooks/usePermission";
import { Role } from "@/shared/types/roles";
import { useCreateClientMutation, type ClientResponse } from "../clientsApi";
import { useGetArtistsQuery, useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { PhoneInput } from "@/shared/components/ui/phone-input";
import { asPhoneCountry } from "@/shared/utils/phoneCountries";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { isValidE164Phone, PHONE_ERROR_MESSAGE } from "@/shared/utils/phoneValidation";

const createSchema = z.object({
  firstName: z.string().min(1, "First name is required"),
  lastName:  z.string().min(1, "Last name is required"),
  email:     z.string().email("Invalid email"),
  artistId:  z.string().min(1, "Select an artist"),
  phone:     z.string().refine(isValidE164Phone, PHONE_ERROR_MESSAGE).optional(),
});

type CreateFormValues = z.infer<typeof createSchema>;

interface CreateClientFormProps {
  onCreated: (client: ClientResponse) => void;
  /** Told when saving starts and ends, for a control outside the form that must wait. */
  onSavingChange?: (saving: boolean) => void;
  /** An owner's form starts with this artist chosen. An artist's clients are always their own. */
  defaultArtistId?: string;
  /** Put before every field's id, so the form can stand on a page that has an "artistId" of its own. */
  idPrefix?: string;
}

/** The fields for a new client: the page /clients/new and the "New client" dialog of a booking share them. */
export function CreateClientForm({ onCreated, onSavingChange, defaultArtistId = "", idPrefix = "" }: CreateClientFormProps) {
  // Preselects the studio's own country in the phone field (the API call is cached app-wide).
  const { data: myStudio } = useGetMyStudioQuery();
  const [createClient, { isLoading }] = useCreateClientMutation();
  // What the server said, for example that the studio already has a client with this email.
  const [refusal, setRefusal] = useState<string | null>(null);

  const isOwnerPlus = usePermission(Role.Owner);
  const { data: artists, isLoading: loadingArtists } = useGetArtistsQuery(undefined, { skip: !isOwnerPlus });
  const { data: myArtist } = useGetMyArtistQuery(undefined, { skip: isOwnerPlus });

  const {
    register,
    handleSubmit,
    control,
    setValue,
    formState: { errors },
  } = useForm<CreateFormValues>({
    resolver: zodResolver(createSchema),
    defaultValues: { artistId: defaultArtistId },
  });

  useEffect(() => {
    if (!isOwnerPlus && myArtist) setValue("artistId", myArtist.id);
  }, [isOwnerPlus, myArtist, setValue]);

  const id = (field: string): string => `${idPrefix}${field}`;
  const errorProps = (field: keyof CreateFormValues) => ({
    "aria-invalid": errors[field] ? true : undefined,
    "aria-describedby": errors[field] ? id(`${field}-error`) : undefined,
  });

  async function onSubmit(values: CreateFormValues) {
    setRefusal(null);
    onSavingChange?.(true);
    const result = await createClient({
      firstName: values.firstName,
      lastName:  values.lastName,
      email:     values.email,
      phone:     values.phone?.trim() || null,
      artistId:  values.artistId,
    });
    onSavingChange?.(false);
    if (result.data) {
      toast.success("Client created.");
      onCreated(result.data);
      return;
    }
    setRefusal(apiErrorBody(result.error)?.message ?? null);
    toast.error("Failed to create client.");
  }

  return (
    <form onSubmit={handleSubmit(onSubmit)} className="space-y-5">
      <div className="grid grid-cols-2 gap-4">
        <div className="space-y-1.5">
          <Label htmlFor={id("firstName")}>First name</Label>
          <Input id={id("firstName")} {...register("firstName")} {...errorProps("firstName")} />
          {errors.firstName && (
            <p id={id("firstName-error")} className="text-xs text-destructive-text">{errors.firstName.message}</p>
          )}
        </div>

        <div className="space-y-1.5">
          <Label htmlFor={id("lastName")}>Last name</Label>
          <Input id={id("lastName")} {...register("lastName")} {...errorProps("lastName")} />
          {errors.lastName && (
            <p id={id("lastName-error")} className="text-xs text-destructive-text">{errors.lastName.message}</p>
          )}
        </div>
      </div>

      <div className="space-y-1.5">
        <Label htmlFor={id("email")}>Email</Label>
        <Input id={id("email")} type="email" {...register("email")} {...errorProps("email")} />
        {errors.email && (
          <p id={id("email-error")} className="text-xs text-destructive-text">{errors.email.message}</p>
        )}
      </div>

      {isOwnerPlus && (
        <div className="space-y-1.5">
          <Label htmlFor={id("artistId")}>Artist</Label>
          <Controller
            control={control}
            name="artistId"
            render={({ field }) => (
              <Select value={field.value} onValueChange={field.onChange}>
                <SelectTrigger
                  id={id("artistId")}
                  aria-label="Select artist"
                  className={cn(errors.artistId && "border-destructive-text")}
                >
                  <SelectValue placeholder={loadingArtists ? "Loading artists…" : "Choose an artist"} />
                </SelectTrigger>
                <SelectContent>
                  {artists?.map((a) => (
                    <SelectItem key={a.id} value={a.id}>
                      {a.firstName} {a.lastName}
                    </SelectItem>
                  ))}
                </SelectContent>
              </Select>
            )}
          />
          {errors.artistId && (
            <p className="text-xs text-destructive-text">{errors.artistId.message}</p>
          )}
        </div>
      )}
      {!isOwnerPlus && <input type="hidden" {...register("artistId")} />}

      <div className="space-y-1.5">
        <Label htmlFor={id("phone")}>Phone (optional)</Label>
        <Controller
          control={control}
          name="phone"
          render={({ field }) => (
            <PhoneInput
              id={id("phone")}
              defaultCountry={asPhoneCountry(myStudio?.countryCode)}
              value={field.value ?? ""}
              onChange={field.onChange}
              onBlur={field.onBlur}
              {...errorProps("phone")}
            />
          )}
        />
        {errors.phone && (
          <p id={id("phone-error")} className="text-xs text-destructive-text">{errors.phone.message}</p>
        )}
      </div>

      {refusal && <p role="alert" className="text-sm text-destructive-text [overflow-wrap:anywhere]">{refusal}</p>}

      <Button
        type="submit"
        className="w-full"
        loading={isLoading}
        disabled={!isOwnerPlus && !myArtist}
      >
        {isLoading ? "Creating…" : "Create Client"}
      </Button>
    </form>
  );
}
