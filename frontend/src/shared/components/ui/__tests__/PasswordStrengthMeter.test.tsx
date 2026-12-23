import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { PasswordStrengthMeter } from "@/shared/components/ui/PasswordStrengthMeter";

describe("PasswordStrengthMeter: what a fair password still needs (ACCOUNT-PAGES)", () => {
  it.each([["password"], ["PASSWORD1"], ["passwordpassword1"]])("%s: names the kinds that are missing", (password) => {
    render(<PasswordStrengthMeter password={password} />);
    expect(screen.getByLabelText("Password strength: Fair")).toHaveTextContent(/— add uppercase, lowercase, and a number$/);
  });

  // It used to ask for three things this password already has.
  it("Passwor1: has all three kinds, so only its length is left", () => {
    render(<PasswordStrengthMeter password="Passwor1" />);
    expect(screen.getByLabelText("Password strength: Fair")).toHaveTextContent(/— a few more characters make it stronger$/);
  });

  it.each([["Pass1"], ["Password12"], ["Password12!x"]])("%s: no such hint when weak, good or strong", (password) => {
    render(<PasswordStrengthMeter password={password} />);
    expect(screen.queryByText(/add uppercase, lowercase|a few more characters/)).not.toBeInTheDocument();
  });
});
