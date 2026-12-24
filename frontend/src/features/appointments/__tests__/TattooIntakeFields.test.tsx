import { describe, it, expect, vi, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { TattooIntakeFields } from "@/features/appointments/components/TattooIntakeFields";
import type { TattooIntakeValues } from "@/features/appointments/components/tattooIntakeValidation";

afterEach(() => cleanup());

const EMPTY: TattooIntakeValues = {
  tattooDescription: "", style: "", referralSource: "", referralSourceOther: "", safetyNotes: "",
};

function renderFields(value: TattooIntakeValues = EMPTY, onChange = vi.fn()) {
  render(<TattooIntakeFields value={value} onChange={onChange} />);
  return onChange;
}

describe("TattooIntakeFields", () => {
  it("keeps its hints on screen while someone types: lines the fields are described by, not placeholders", () => {
    renderFields({ ...EMPTY, tattooDescription: "A moth", safetyNotes: "Latex" });
    expect(screen.getByLabelText(/what would you like done/i))
      .toHaveAccessibleDescription("Style, size, and anything the design should include.");
    expect(screen.getByLabelText(/anything your artist should know/i))
      .toHaveAccessibleDescription("Medical conditions, allergies, medicines or skin concerns.");
  });

  it("renders the tattoo description field", () => {
    renderFields();
    expect(screen.getByLabelText(/what would you like done/i)).toBeInTheDocument();
  });

  it("renders the referral source selector", () => {
    renderFields();
    expect(screen.getByLabelText(/how did you hear about the studio/i)).toBeInTheDocument();
  });

  it("renders the safety notes field", () => {
    renderFields();
    expect(screen.getByLabelText(/anything your artist should know/i)).toBeInTheDocument();
  });

  it("does not show the 'tell us where' field until Other is selected", () => {
    renderFields();
    expect(screen.queryByLabelText(/tell us where you heard about the studio/i)).not.toBeInTheDocument();
  });

  it("shows the 'tell us where' field when referralSource is Other", () => {
    renderFields({ ...EMPTY, referralSource: "Other" });
    expect(screen.getByLabelText(/tell us where you heard about the studio/i)).toBeInTheDocument();
  });

  it("typing in the description field calls onChange with the updated value", async () => {
    const user = userEvent.setup();
    const onChange = renderFields();

    await user.type(screen.getByLabelText(/what would you like done/i), "A");

    expect(onChange).toHaveBeenCalledWith(expect.objectContaining({ tattooDescription: "A" }));
  });

  it("selecting a referral source option calls onChange with that option", async () => {
    const user = userEvent.setup();
    const onChange = renderFields();

    await user.click(screen.getByLabelText(/how did you hear about the studio/i));
    await user.click(await screen.findByRole("option", { name: "Instagram" }));

    expect(onChange).toHaveBeenCalledWith(expect.objectContaining({ referralSource: "Instagram" }));
  });

  it("shows the tattooDescriptionError message when provided", () => {
    render(
      <TattooIntakeFields
        value={EMPTY}
        onChange={vi.fn()}
        tattooDescriptionError="Tell us what you'd like done."
      />,
    );
    expect(screen.getByText("Tell us what you'd like done.")).toBeInTheDocument();
  });

  it("shows the referralSourceOtherError message when Other is selected and error is set", () => {
    render(
      <TattooIntakeFields
        value={{ ...EMPTY, referralSource: "Other" }}
        onChange={vi.fn()}
        referralSourceOtherError="Please tell us where."
      />,
    );
    expect(screen.getByText("Please tell us where.")).toBeInTheDocument();
  });

  // ── Style ───────────────────────────────────────────────────────────────────

  it("renders the style selector", () => {
    renderFields();
    expect(screen.getByLabelText(/style \(optional\)/i)).toBeInTheDocument();
  });

  it("renders all 8 style options", async () => {
    const user = userEvent.setup();
    renderFields();

    await user.click(screen.getByLabelText(/style \(optional\)/i));

    for (const label of [
      "Blackwork", "Realism", "Traditional", "Geometric",
      "Fineline", "Watercolor", "Neo-Traditional", "Japanese",
    ]) {
      expect(await screen.findByRole("option", { name: label })).toBeInTheDocument();
    }
  });

  it("selecting a style option calls onChange with that style", async () => {
    const user = userEvent.setup();
    const onChange = renderFields();

    await user.click(screen.getByLabelText(/style \(optional\)/i));
    await user.click(await screen.findByRole("option", { name: "Japanese" }));

    expect(onChange).toHaveBeenCalledWith(expect.objectContaining({ style: "japanese" }));
  });
});
