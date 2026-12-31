import { forwardRef, type InputHTMLAttributes } from "react";
import { Input } from "@/shared/components/ui/input";
import { cn } from "@/shared/utils/cn";

const DIGITS = 6;

interface CodeInputProps extends Omit<InputHTMLAttributes<HTMLInputElement>, "value" | "onChange" | "type"> {
  value: string;
  isRecoveryCode: boolean;
  onValue: (value: string) => void;
  /** The sixth digit is there: typed, pasted or filled in by the phone. */
  onComplete?: (code: string) => void;
}

/** One field for a code of the authenticator app, or for a recovery code. "123 456" can be pasted as it is. */
export const CodeInput = forwardRef<HTMLInputElement, CodeInputProps>(
  ({ value, isRecoveryCode, onValue, onComplete, className, ...props }, ref) => (
    <Input
      {...props}
      ref={ref}
      type="text"
      value={value}
      inputMode={isRecoveryCode ? "text" : "numeric"}
      autoComplete={isRecoveryCode ? "off" : "one-time-code"}
      autoCapitalize={isRecoveryCode ? "characters" : "off"}
      autoCorrect="off"
      spellCheck={false}
      onChange={(event) => {
        if (isRecoveryCode) {
          onValue(event.target.value);
          return;
        }
        const digits = event.target.value.replace(/\D/g, "").slice(0, DIGITS);
        onValue(digits);
        if (digits.length === DIGITS && digits !== value) onComplete?.(digits);
      }}
      className={cn(className, "font-mono", !isRecoveryCode && "tracking-[0.25em]")}
    />
  ),
);
CodeInput.displayName = "CodeInput";
