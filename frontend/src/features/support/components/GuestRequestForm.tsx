import { useState, type ReactElement } from "react";
import { useForm } from "react-hook-form";
import { zodResolver } from "@hookform/resolvers/zod";
import { z } from "zod";
import { useAppSelector } from "@/app/hooks";
import { Field, FieldError, SendRow } from "@/features/feedback/components/RequestFields";
import type { SupportRequestSent } from "@/features/feedback/feedback.types";
import { fieldProps, requestText } from "@/features/feedback/requestForm";
import { Input } from "@/shared/components/ui/input";
import { StatusMessage } from "@/shared/components/ui/status-message";
import { Textarea } from "@/shared/components/ui/textarea";
import { cn } from "@/shared/utils/cn";
import { requestDraft } from "../requestDraft";
import { useSendGuestSupportRequestMutation } from "../supportApi";
import { chatOf, VISITOR } from "../supportChatSlice";
import { readSupportSession } from "../supportSession";
import { useRequestPictures } from "../useRequestPictures";
import { PictureEditorFor } from "./AddPicture";
import { RequestPictures } from "./RequestPictures";

const schema = z.object({
  text: requestText,
  email: z.string().trim().min(1, "Leave an email address, so we can answer.")
    .pipe(z.email("That doesn't look like an email address.").max(254, "That email address is too long.")),
  consent: z.boolean().refine((ticked) => ticked, "Tick the box, so we may use your email to answer."),
});
type FormValues = z.infer<typeof schema>;

/** A visitor's request to a person. It always goes to the TattooOS team, and the answer comes by email. */
export function GuestRequestForm({ takesPictures = false }: { takesPictures?: boolean }): ReactElement {
  const draft = requestDraft(useAppSelector((s) => chatOf(s.supportChat, VISITOR)));
  const [send] = useSendGuestSupportRequestMutation();
  const pictures = useRequestPictures(takesPictures, draft.pictures);
  const [hasFailed, setHasFailed] = useState<boolean>(false);
  const [sent, setSent] = useState<SupportRequestSent | null>(null);
  const { register, handleSubmit, formState: { errors, isSubmitting } } = useForm<FormValues>({
    resolver: zodResolver(schema),
    defaultValues: { text: draft.text, email: "", consent: false },
  });

  async function onSubmit(values: FormValues): Promise<void> {
    setHasFailed(false);
    try {
      // The session is read after the upload, which may have started it.
      setSent(await pictures.sendWith(draft.conversationId, (conversationId, screenshotIds) =>
        send({ ...values, sessionToken: readSupportSession(), conversationId, ...(screenshotIds.length > 0 && { screenshotIds }) }).unwrap()));
    } catch {
      setHasFailed(true);
    }
  }

  if (sent) {
    return (
      <StatusMessage kind="success">
        Sent. The TattooOS team reads it and answers by email. Your number is <strong>{sent.reference}</strong>.
      </StatusMessage>
    );
  }
  return (
    <form noValidate className={cn("space-y-4 pt-1", pictures.adder.isOver && "bg-accent")} onSubmit={handleSubmit(onSubmit)} {...pictures.adder.area}>
      <Field id="guest-text" label="Message" error={errors.text?.message}>
        <Textarea rows={6} placeholder="What do you need help with?" disabled={isSubmitting} {...register("text")} {...fieldProps("guest-text", errors.text?.message)} />
      </Field>
      {takesPictures && <RequestPictures state={pictures} disabled={isSubmitting} />}
      <Field id="guest-email" label="Your email" error={errors.email?.message}>
        <Input type="email" autoComplete="email" disabled={isSubmitting} {...register("email")} {...fieldProps("guest-email", errors.email?.message)} />
      </Field>
      <div>
        <label className="flex min-h-10 items-center gap-2 text-sm">
          <input
            type="checkbox" className="size-4 shrink-0" disabled={isSubmitting} {...register("consent")}
            aria-invalid={errors.consent !== undefined} aria-describedby={errors.consent && "guest-consent-error"}
          />
          We&apos;ll use this email only to answer this request
        </label>
        <FieldError id="guest-consent" error={errors.consent?.message} />
      </div>
      <p className="text-sm text-muted-foreground">The TattooOS team reads this and answers by email.</p>
      <SendRow isLoading={isSubmitting} isError={hasFailed} />
      <PictureEditorFor adder={pictures.adder} onAdd={pictures.add} />
    </form>
  );
}
