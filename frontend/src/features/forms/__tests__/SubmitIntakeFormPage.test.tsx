import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, fireEvent, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { consentFormsApi } from "@/features/forms/consentFormsApi";
import { intakeFormsApi } from "@/features/forms/intakeFormsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { filesApi } from "@/shared/api/filesApi";
import { SubmitIntakeFormPage } from "@/features/forms/components/SubmitIntakeFormPage";
import type { IntakeFormResponse } from "@/features/forms/form.types";

// ── Seed data ──────────────────────────────────────────────────────────────────

const NO_CONSENT_TEMPLATE = { id: null, kind: "IntakeFormConsent", version: "", bodyText: "" };

const SUBMITTED_FORM: IntakeFormResponse = {
  id: "if-1", studioId: "s-001", clientId: "u1", appointmentId: null,
  formData: "{}", fileUrl: null, submittedAt: "2024-06-01T10:00:00Z", createdAt: "2024-06-01T10:00:00Z",
};

const FULL_TEMPLATE = {
  id: "tpl-1",
  studioId: "s-001",
  isActive: true,
  createdAt: "2024-01-01T00:00:00Z",
  updatedAt: "2024-01-01T00:00:00Z",
  fieldSchemaJson: JSON.stringify([
    { label: "Allergies",  type: "Text",     required: true },
    { label: "Notes",      type: "Textarea", required: false },
    { label: "Skin type",  type: "Select",   required: true, options: ["Oily", "Dry"] },
    { label: "Confirm ok", type: "Checkbox", required: true },
    { label: "DOB",        type: "Date",     required: false },
  ]),
};

// ── MSW server ─────────────────────────────────────────────────────────────────

let capturedBody: Record<string, unknown> | undefined;
let presignBodies: Record<string, unknown>[] = [];

// RUN12: what the presign answers for a non-portfolio folder is a private reference, not an address.
const PRESIGN_UPLOAD_URL = "http://localhost/r2-upload";
const PRIVATE_REF = "r2-private:s-001/intake/pending/session/abc.jpg";

const server = setupServer(
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "s-001", timezone: "Europe/Tirane" })),
  http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/consent-forms/active-template", () => HttpResponse.json(NO_CONSENT_TEMPLATE)),
  http.get("http://localhost/api/v1/intake-forms/active-template", () => HttpResponse.json(null)),
  http.post("http://localhost/api/v1/intake-forms", async ({ request }) => {
    capturedBody = (await request.json()) as Record<string, unknown>;
    return HttpResponse.json(SUBMITTED_FORM, { status: 201 });
  }),
  http.post("http://localhost/api/v1/files/presign", async ({ request }) => {
    presignBodies.push((await request.json()) as Record<string, unknown>);
    return HttpResponse.json({ uploadUrl: PRESIGN_UPLOAD_URL, publicUrl: PRIVATE_REF });
  }),
  http.put(PRESIGN_UPLOAD_URL, () => new HttpResponse(null, { status: 200 })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); capturedBody = undefined; presignBodies = []; });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                           authReducer,
      ui:                             uiReducer,
      [appointmentsApi.reducerPath]:  appointmentsApi.reducer,
      [consentFormsApi.reducerPath]:  consentFormsApi.reducer,
      [intakeFormsApi.reducerPath]:   intakeFormsApi.reducer,
      [studiosApi.reducerPath]:       studiosApi.reducer,
      [filesApi.reducerPath]:         filesApi.reducer,
    },
    middleware: (gd) => gd().concat(
      appointmentsApi.middleware, consentFormsApi.middleware, intakeFormsApi.middleware, studiosApi.middleware,
      filesApi.middleware,
    ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake-token", tenantId: "s-001", role: "client", pendingReferralCode: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage(entry = "/forms/intake/new") {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter initialEntries={[entry]}>
        <SubmitIntakeFormPage />
      </MemoryRouter>
    </Provider>,
  );
}

function attachmentInput(): HTMLInputElement {
  return screen.getByTestId("intake-attachment-input") as HTMLInputElement;
}

function makeFile(name: string, type: string, size?: number): File {
  const file = new File(["x"], name, { type });
  if (size !== undefined) Object.defineProperty(file, "size", { value: size });
  return file;
}

async function fillFallbackAndConsent(user: ReturnType<typeof userEvent.setup>) {
  await user.type(await screen.findByLabelText("Medical history & notes"), "No known allergies at all");
  await user.click(screen.getByLabelText(/I consent/i));
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SubmitIntakeFormPage", () => {
  describe("no active template (fallback)", () => {
    it("renders the default single 'Medical history & notes' textarea", async () => {
      renderPage();
      expect(await screen.findByLabelText("Medical history & notes")).toBeInTheDocument();
    });

    it("does not render any dynamic field", async () => {
      renderPage();
      await screen.findByLabelText("Medical history & notes");
      expect(screen.queryByText("Allergies")).not.toBeInTheDocument();
    });

    it("shows the 10-character minimum error on too-short input", async () => {
      const user = userEvent.setup();
      renderPage();
      await user.type(await screen.findByLabelText("Medical history & notes"), "short");
      await user.click(screen.getByLabelText(/I consent/i));
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      expect(await screen.findByText("Please provide at least 10 characters")).toBeInTheDocument();
    });

    it("submits formData as the raw textarea string", async () => {
      const user = userEvent.setup();
      renderPage();
      await user.type(await screen.findByLabelText("Medical history & notes"), "No known allergies at all");
      await user.click(screen.getByLabelText(/I consent/i));
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");
      expect(capturedBody?.formData).toBe("No known allergies at all");
    });

    it("pre-selects the appointment named in ?appointmentId= (the client appointment page links here)", async () => {
      const user = userEvent.setup();
      renderPage("/forms/intake/new?appointmentId=appt-001");
      await user.type(await screen.findByLabelText("Medical history & notes"), "No known allergies at all");
      await user.click(screen.getByLabelText(/I consent/i));
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");
      expect(capturedBody?.appointmentId).toBe("appt-001");
    });
  });

  // RUN12: an upload button replaces the box for pasting an address.
  describe("attachment", () => {
    it("offers an upload button with its hint, and no address box", async () => {
      renderPage();
      await screen.findByLabelText("Medical history & notes");
      expect(screen.getByRole("button", { name: "Add a photo or PDF" })).toBeInTheDocument();
      expect(screen.getByText("Attachment (optional)")).toBeInTheDocument();
      expect(screen.getByText("JPG, PNG, WEBP or PDF, up to 25 MB.")).toBeInTheDocument();
      expect(screen.queryByPlaceholderText("https://…")).not.toBeInTheDocument();
      expect(screen.queryByText(/Attachment URL/)).not.toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Add a photo or PDF" })).toHaveAttribute("aria-describedby", "fileUrl-hint");
    });

    it("while uploading: the button says so and Submit waits; then the file is shown and its reference submitted", async () => {
      let finishUpload: () => void = () => undefined;
      server.use(http.put(PRESIGN_UPLOAD_URL, () =>
        new Promise<Response>((resolve) => { finishUpload = () => resolve(new HttpResponse(null, { status: 200 })); })));
      const user = userEvent.setup();
      renderPage();
      await fillFallbackAndConsent(user);

      await user.upload(attachmentInput(), makeFile("arm.jpg", "image/jpeg"));

      const busy = await screen.findByRole("button", { name: /Uploading…/ });
      expect(busy).toHaveAttribute("aria-busy", "true");
      const submit = screen.getByRole("button", { name: /submit intake form/i });
      expect(submit).toHaveAttribute("aria-disabled", "true");
      await user.click(submit);
      expect(capturedBody).toBeUndefined();

      finishUpload();
      expect(await screen.findByText("arm.jpg")).toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Remove arm.jpg" })).toBeInTheDocument();
      expect(presignBodies).toHaveLength(1);
      expect(String(presignBodies[0].objectKey)).toMatch(/^intake\/pending\/[^/]+\/\d+-[^/]+\.jpg$/);
      expect(presignBodies[0].contentType).toBe("image/jpeg");

      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");
      expect(capturedBody?.fileUrl).toBe(PRIVATE_REF);
    });

    it("a PDF is accepted too", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByLabelText("Medical history & notes");
      await user.upload(attachmentInput(), makeFile("letter.pdf", "application/pdf"));
      expect(await screen.findByText("letter.pdf")).toBeInTheDocument();
      expect(String(presignBodies[0].objectKey)).toMatch(/\.pdf$/);
    });

    it("Remove clears the value: the button is back and nothing is submitted", async () => {
      const user = userEvent.setup();
      renderPage();
      await fillFallbackAndConsent(user);
      await user.upload(attachmentInput(), makeFile("arm.jpg", "image/jpeg"));
      await user.click(await screen.findByRole("button", { name: "Remove arm.jpg" }));

      expect(screen.queryByText("arm.jpg")).not.toBeInTheDocument();
      expect(screen.getByRole("button", { name: "Add a photo or PDF" })).toBeInTheDocument();
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");
      expect(capturedBody?.fileUrl).toBeNull();
    });

    it("refuses a file over the size limit before asking for an upload URL", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByLabelText("Medical history & notes");
      await user.upload(attachmentInput(), makeFile("huge.jpg", "image/jpeg", 25 * 1024 * 1024 + 1));

      expect(await screen.findByRole("alert")).toHaveTextContent("This file is too large. Files can be up to 25 MB.");
      expect(screen.getByRole("button", { name: "Add a photo or PDF" })).toHaveAttribute("aria-describedby", "fileUrl-hint fileUrl-error");
      expect(presignBodies).toHaveLength(0);
    });

    it("refuses a type the server doesn't take before asking for an upload URL", async () => {
      renderPage();
      await screen.findByLabelText("Medical history & notes");
      // userEvent.upload drops files the accept attribute excludes; fireEvent lets the component's own check run.
      const input = attachmentInput();
      Object.defineProperty(input, "files", { value: [makeFile("notes.txt", "text/plain")], configurable: true });
      fireEvent.change(input);

      expect(await screen.findByRole("alert")).toHaveTextContent("Only JPG, PNG, WEBP or PDF files can be added.");
      expect(presignBodies).toHaveLength(0);
    });

    it("a failed upload URL request is shown, and the form still sends without a file", async () => {
      server.use(http.post("http://localhost/api/v1/files/presign", () => new HttpResponse(null, { status: 500 })));
      const user = userEvent.setup();
      renderPage();
      await fillFallbackAndConsent(user);
      await user.upload(attachmentInput(), makeFile("arm.jpg", "image/jpeg"));

      expect(await screen.findByRole("alert")).toHaveTextContent("Failed to get upload URL.");
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");
      await waitFor(() => expect(capturedBody?.fileUrl).toBeNull());
    });
  });

  describe("with an active template", () => {
    beforeEach(() => {
      server.use(
        http.get("http://localhost/api/v1/intake-forms/active-template", () => HttpResponse.json(FULL_TEMPLATE)),
      );
    });

    it("renders all five field types instead of the fallback textarea", async () => {
      renderPage();
      expect(await screen.findByLabelText(/Allergies/)).toBeInTheDocument();
      expect(screen.queryByLabelText("Medical history & notes")).not.toBeInTheDocument();
      expect(screen.getByLabelText(/Notes/)).toBeInTheDocument();
      expect(screen.getByText("Skin type")).toBeInTheDocument();
      expect(screen.getByLabelText(/Confirm ok/)).toBeInTheDocument();
      expect(screen.getByLabelText(/DOB/)).toBeInTheDocument();
    });

    it("blocks submission when a required field is empty", async () => {
      const user = userEvent.setup();
      renderPage();
      await screen.findByLabelText(/Allergies/);
      await user.click(screen.getByLabelText(/I consent/i));
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      expect(await screen.findAllByText("This field is required.")).not.toHaveLength(0);
      expect(capturedBody).toBeUndefined();
    });

    it("submits formData as JSON keyed by field label", async () => {
      const user = userEvent.setup();
      renderPage();
      await user.type(await screen.findByLabelText(/Allergies/), "Peanuts");
      await user.click(screen.getByRole("combobox", { name: /skin type/i }));
      await user.click(await screen.findByRole("option", { name: "Oily" }));
      await user.click(screen.getByLabelText(/Confirm ok/));
      await user.click(screen.getByLabelText(/I consent/i));
      await user.click(screen.getByRole("button", { name: /submit intake form/i }));
      await screen.findByText("Intake form submitted!");

      const parsed = JSON.parse(capturedBody?.formData as string);
      expect(parsed.Allergies).toBe("Peanuts");
      expect(parsed["Confirm ok"]).toBe(true);
      expect(parsed["Skin type"]).toBe("Oily");
    });
  });
});
