import { zodResolver } from "@hookform/resolvers/zod";
import { AlertCircle, CheckCircle, Loader2 } from "lucide-react";
import { useForm } from "react-hook-form";
import { Link } from "react-router-dom";
import { z } from "zod";
import { AuthShellFooter } from "@/shared/components/AuthShellFooter";
import { Alert, AlertDescription } from "@/shared/components/ui/alert";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent, CardHeader, CardTitle } from "@/shared/components/ui/card";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { useRequestPasswordResetMutation } from "../authApi";
import { TattooOSLogo } from "@/shared/components/TattooOSLogo";

const schema = z.object({
  email: z.string().min(1, "Email is required").email("Enter a valid email"),
});

type FormValues = z.infer<typeof schema>;

export function ForgotPasswordPage() {
  const [requestReset, { isLoading, isSuccess, error }] = useRequestPasswordResetMutation();

  const { register, handleSubmit, formState: { errors } } = useForm<FormValues>({
    resolver: zodResolver(schema),
  });

  async function onSubmit(values: FormValues) {
    try {
      await requestReset(values.email).unwrap();
    } catch {
      // surfaced via error state
    }
  }

  const serverError = error
    ? "data" in error
      ? (error.data as { message?: string })?.message ?? "Something went wrong."
      : "Unable to reach the server."
    : null;

  return (
    <div className="min-h-screen flex items-center justify-center bg-background p-4 relative overflow-hidden">
      {/* Decorative background glow — purely visual */}
      <div
        className="pointer-events-none absolute inset-0"
        style={{
          background:
            "radial-gradient(ellipse 90% 55% at 50% -5%, rgba(113,113,122,0.18) 0%, transparent 100%)",
        }}
        aria-hidden="true"
      />
      <div className="w-full max-w-md space-y-6 relative">
        <div className="flex flex-col items-center gap-2 text-center">
          {/* Brand master 1.0.0 header lockup (189x32). m-2 keeps the package's 8px clear space. */}
          <TattooOSLogo variant="header" className="m-2" />
          <p className="text-sm text-muted-foreground">Tattoo Studio Management</p>
        </div>

        <Card>
          <CardHeader>
            <CardTitle as="h1">Reset password</CardTitle>
          </CardHeader>
          <CardContent>
            {isSuccess ? (
              <div className="flex flex-col items-center gap-3 py-4 text-center">
                <CheckCircle aria-hidden="true" className="h-8 w-8 text-green-500" />
                <p className="text-sm">
                  If an account exists for that email, a reset link has been sent.
                </p>
              </div>
            ) : (
              <form onSubmit={handleSubmit(onSubmit)} noValidate className="space-y-4">
                <div className="space-y-1.5">
                  <Label htmlFor="email">Email</Label>
                  <Input
                    id="email"
                    type="email"
                    autoComplete="email"
                    placeholder="you@example.com"
                    {...register("email")}
                    aria-invalid={!!errors.email}
                    aria-describedby={errors.email ? "email-error" : undefined}
                  />
                  {errors.email && (
                    <p id="email-error" className="text-xs text-destructive-text" role="alert">
                      {errors.email.message}
                    </p>
                  )}
                </div>

                {serverError && (
                  <Alert variant="destructive" role="alert">
                    <AlertCircle className="h-4 w-4" />
                    <AlertDescription>{serverError}</AlertDescription>
                  </Alert>
                )}

                <Button type="submit" className="w-full" disabled={isLoading}>
                  {isLoading && <Loader2 className="mr-2 h-4 w-4 animate-spin" />}
                  Send reset link
                </Button>
              </form>
            )}

            <AuthShellFooter>
              <Link to="/login" className="underline underline-offset-4 hover:text-link py-2 inline-block">
                Back to sign in
              </Link>
            </AuthShellFooter>
          </CardContent>
        </Card>
      </div>
    </div>
  );
}
