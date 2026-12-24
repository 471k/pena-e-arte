import { useState, type ReactElement } from "react";
import { useForm, useWatch } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { useAppSelector } from "@/app/hooks";
import { useGetMyStudiosQuery } from "@/features/auth/authApi";
import { PictureEditorFor } from "@/features/support/components/AddPicture";
import { RequestPictures } from "@/features/support/components/RequestPictures";
import type { RequestDraft } from "@/features/support/requestDraft";
import { useRequestPictures } from "@/features/support/useRequestPictures";
import { Textarea } from "@/shared/components/ui/textarea";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { useSendSupportRequestMutation } from "../feedbackApi";
import type { SendSupportRequest, SupportCategory, SupportReader, SupportRequestSent } from "../feedback.types";
import { fieldProps, requestText } from "../requestForm";
import { Field, FieldError, SendRow } from "./RequestFields";

const TEAM_ONLY = "The TattooOS team reads this. Your studio won't see it.";
const READER_WORDS: Record<SupportReader, string> = {
  PlatformAdmin: "The TattooOS team reads this and answers here and by email.",
  StudioOwner: "Your studio's owner reads this and answers here and by email.",
};
const CATEGORIES: [SupportCategory, string][] = [
  ["Studio", "A booking or my studio"],
  ["Platform", "How the app works"],
  ["Account", "My account or signing in"],
  ["Other", "Something else"],
];
const SELECT = "h-10 w-full rounded-md border border-input bg-background px-3 text-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring "
  + "disabled:cursor-not-allowed disabled:opacity-50";
const CHOICE = "flex min-h-10 items-center gap-2 text-sm";

const readers = ["StudioOwner", "PlatformAdmin"] as const;
const schema = z.object({
  reader: z.enum(readers).nullish(),
  studioId: z.string(),
  category: z.enum(["Studio", "Platform", "Account", "Other"], { error: "Pick what it's about." }),
  text: requestText,
  aboutStudioOwner: z.boolean(),
});
const schemaThatAsksWho = schema.extend({ reader: z.enum(readers, { error: "Pick who should read this." }) });
type FormInput = z.input<typeof schema>;
type FormValues = z.output<typeof schema>;

interface SupportRequestFormProps {
  /** Filled in from the chat with the assistant. */
  draft?: RequestDraft;
  /** Pictures are switched on. */
  takesPictures?: boolean;
  onSent: (sent: SupportRequestSent) => void;
}

/**
 * A request to a person, from someone who is signed in. The server decides who gets it (SupportRequestRouting); what is
 * said here about the reader follows the same rules as far as the browser can know them.
 */
export function SupportRequestForm({ draft, takesPictures = false, onSent }: SupportRequestFormProps): ReactElement {
  const role = useAppSelector((s) => s.auth.role);
  const currentStudioId = useAppSelector((s) => s.auth.tenantId);
  const [send] = useSendSupportRequestMutation();
  const pictures = useRequestPictures(takesPictures, draft?.pictures ?? []);
  const [hasFailed, setHasFailed] = useState<boolean>(false);

  const teamOnly: boolean = draft?.teamOnly ?? false;
  const mayPickStudio: boolean = !teamOnly && (role === Role.Client || role === Role.Artist);
  const { data: studios = [] } = useGetMyStudiosQuery(undefined, { skip: !mayPickStudio || currentStudioId !== null || role !== Role.Client });
  // An owner would ask themselves, and someone without a studio has none to ask.
  const asksWho: boolean = mayPickStudio && (currentStudioId !== null || studios.length > 0);
  const asksWhich: boolean = currentStudioId === null && studios.length > 1;

  const { register, handleSubmit, control, formState: { errors, isSubmitting } } = useForm<FormInput, unknown, FormValues>({
    resolver: zodResolver(asksWho ? schemaThatAsksWho : schema),
    defaultValues: { reader: draft?.toStudio ? "StudioOwner" : undefined, studioId: "", text: draft?.text ?? "", aboutStudioOwner: false },
  });
  const [reader, aboutStudioOwner] = useWatch({ control, name: ["reader", "aboutStudioOwner"] });
  const toStudio: boolean = asksWho && reader === "StudioOwner";
  const readBy: string = teamOnly || (toStudio && aboutStudioOwner) ? TEAM_ONLY
    : asksWho && !reader ? "" // nobody picked yet, so nothing is promised
    : READER_WORDS[toStudio ? "StudioOwner" : "PlatformAdmin"];

  async function onSubmit(values: FormValues): Promise<void> {
    const request: Omit<SendSupportRequest, "conversationId" | "screenshotIds"> = {
      text: values.text,
      category: values.category,
      reader: toStudio ? "StudioOwner" : "PlatformAdmin",
      aboutStudioOwner: toStudio && values.aboutStudioOwner,
      studioId: toStudio && currentStudioId === null ? values.studioId || studios[0].studioId : null,
    };
    setHasFailed(false);
    try {
      onSent(await pictures.sendWith(draft?.conversationId ?? null, (conversationId, screenshotIds) =>
        send({ ...request, conversationId, ...(screenshotIds.length > 0 && { screenshotIds }) }).unwrap()));
    } catch {
      setHasFailed(true);
    }
  }

  return (
    <form noValidate className={cn("space-y-4 pt-1", pictures.adder.isOver && "bg-accent")} onSubmit={handleSubmit(onSubmit)} {...pictures.adder.area}>
      {asksWho && (
        <fieldset aria-describedby={errors.reader && "support-reader-error"}>
          <legend className="text-sm font-medium">Who should read this?</legend>
          <label className={CHOICE}><input type="radio" value="StudioOwner" disabled={isSubmitting} {...register("reader")} />My studio</label>
          <label className={CHOICE}><input type="radio" value="PlatformAdmin" disabled={isSubmitting} {...register("reader")} />The TattooOS team</label>
          <FieldError id="support-reader" error={errors.reader?.message} />
        </fieldset>
      )}

      {toStudio && asksWhich && (
        <Field id="support-studio" label="Which studio?" error={undefined}>
          <select id="support-studio" disabled={isSubmitting} className={SELECT} {...register("studioId")}>
            {studios.map((s) => <option key={s.studioId} value={s.studioId}>{s.name}</option>)}
          </select>
        </Field>
      )}

      <Field id="support-category" label="What's it about?" error={errors.category?.message}>
        <select
          disabled={isSubmitting} defaultValue="" {...register("category")}
          {...fieldProps("support-category", errors.category?.message)}
          className={cn(SELECT, errors.category && "border-destructive-text")}
        >
          <option value="" disabled>Pick one</option>
          {CATEGORIES.map(([value, words]) => <option key={value} value={value}>{words}</option>)}
        </select>
      </Field>

      <Field id="support-body" label="Message" error={errors.text?.message}>
        <Textarea
          rows={6} placeholder="What do you need help with?" disabled={isSubmitting} {...register("text")}
          {...fieldProps("support-body", errors.text?.message)}
        />
      </Field>

      {takesPictures && <RequestPictures state={pictures} disabled={isSubmitting} />}

      {toStudio && (
        <label className={CHOICE}>
          <input type="checkbox" className="size-4 shrink-0" disabled={isSubmitting} {...register("aboutStudioOwner")} />
          This is about the studio owner
        </label>
      )}

      <p className="text-sm text-muted-foreground" aria-live="polite">{readBy}</p>
      <SendRow isLoading={isSubmitting} isError={hasFailed} />
      <PictureEditorFor adder={pictures.adder} onAdd={pictures.add} />
    </form>
  );
}
