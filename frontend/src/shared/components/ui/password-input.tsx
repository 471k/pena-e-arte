import * as React from "react";
import { Eye, EyeOff } from "lucide-react";
import { cn } from "@/shared/utils/cn";
import { Input } from "./input";
import type { InputProps } from "./input";

export const PasswordInput = React.forwardRef<HTMLInputElement, Omit<InputProps, "type">>(
  ({ className, ...props }, ref) => {
    const [show, setShow] = React.useState(false);
    return (
      <div className="relative">
        <Input
          {...props}
          ref={ref}
          type={show ? "text" : "password"}
          className={cn(className, "pr-12")}
        />
        <button
          type="button"
          aria-label={show ? "Hide password" : "Show password"}
          onClick={() => setShow((v) => !v)}
          // Centred on the field, whatever its height: 44px in a 40px field reaches 2px past it above and below.
          className="absolute top-1/2 right-0 flex size-11 -translate-y-1/2 items-center justify-center
                     text-muted-foreground hover:text-foreground transition-colors
                     cursor-pointer
                     focus-visible:outline-hidden focus-visible:ring-2
                     focus-visible:ring-ring focus-visible:ring-offset-1 rounded-sm"
        >
          {show ? <EyeOff className="h-4 w-4" /> : <Eye className="h-4 w-4" />}
        </button>
      </div>
    );
  }
);
PasswordInput.displayName = "PasswordInput";
