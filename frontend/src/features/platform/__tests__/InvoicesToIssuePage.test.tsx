import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { InvoicesToIssuePage } from "@/features/platform/components/InvoicesToIssuePage";
import type { InvoiceToIssue, InvoicesToIssueResponse } from "@/features/platform/platform.types";
import { toast } from "sonner";

// RUN17 (D3-D6): the admin's "Invoices to issue". Fake ids only.
vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const API = "http://localhost/api/v1";

const DUE: InvoiceToIssue = {
  kind: "Charge", sourceId: "c-1", studioId: "s-1", studioName: "Ink Lab", isTestStudio: false,
  receivedAt: "2026-12-17T09:00:00Z", dueBy: "2026-12-20T09:00:00Z", status: "Due",
  buyer: {
    isComplete: true, fromIssuedRecord: false, name: "Test Owner", address: "Rruga Test 2, Durres, AL",
    idKind: "PersonalNumber", nipt: null, personalNumber: "Z99999999Z", personalNumberLast3: "99Z", personalNumberUnreadable: false,
  },
  planName: "Solo", interval: "Monthly", periodStart: "2026-12-17T09:00:00Z", periodEnd: "2027-01-17T09:00:00Z",
  amount: 20, currency: "EUR", amountLek: 1962.4, rate: 98.12, rateDate: "2026-12-17",
  correctsSourceId: null, correctsNivf: null, nivf: null, issuedOn: null, recordedAt: null, notNeededReason: null,
  paymentMethod: null,
};
const TEST_ROW: InvoiceToIssue = {
  ...DUE, sourceId: "c-2", studioId: "s-2", studioName: "Test One", isTestStudio: true, status: "NotNeeded",
  notNeededReason: "Test studio", currency: "ALL", amount: 2000, amountLek: 2000, rate: null, rateDate: null,
  buyer: { ...DUE.buyer, idKind: "Nipt", nipt: "X00000000T", personalNumber: null, personalNumberLast3: null, name: "Test Studio" },
};
const NO_DETAILS: InvoiceToIssue = {
  ...DUE, sourceId: "c-3", status: "Overdue",
  buyer: { ...DUE.buyer, isComplete: false, name: null, address: null, idKind: "None", personalNumber: null, personalNumberLast3: null },
};

const COUNTS = { due: 1, overdue: 1, issued: 0, notNeeded: 1 };
let lastParams: URLSearchParams | null = null;
let response: InvoicesToIssueResponse = { items: [DUE, NO_DETAILS], counts: COUNTS };
let posted: { url: string; method: string; body: unknown }[] = [];

const server = setupServer(
  http.get(`${API}/platform/invoices-to-issue`, ({ request }) => {
    lastParams = new URL(request.url).searchParams;
    return HttpResponse.json(response);
  }),
  http.post(`${API}/platform/invoices-to-issue/:kind/:id/nivf`, async ({ request }) => {
    posted.push({ url: request.url, method: "POST", body: await request.json() });
    return new HttpResponse(null, { status: 204 });
  }),
  http.put(`${API}/platform/invoices-to-issue/:kind/:id/:what`, async ({ request }) => {
    posted.push({ url: request.url, method: "PUT", body: await request.json() });
    return new HttpResponse(null, { status: 204 });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers(); cleanup(); vi.clearAllMocks();
  response = { items: [DUE, NO_DETAILS], counts: COUNTS }; posted = []; lastParams = null;
});
afterAll(() => server.close());

function Search() {
  return <span data-testid="search">{useLocation().search}</span>;
}

function renderPage(entry = "/platform/invoices") {
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[entry]}>
        <Routes><Route path="/platform/invoices" element={<><InvoicesToIssuePage /><Search /></>} /></Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe("InvoicesToIssuePage", () => {
  it("opens on the items to issue, with the count, the deadline, the buyer and both amounts", async () => {
    renderPage();

    const row = await screen.findByTestId("invoice-row-c-1");
    expect(lastParams?.get("status")).toBe("Open");
    expect(screen.getByLabelText("2 to issue")).toBeInTheDocument();
    expect(row).toHaveTextContent("17 Dec 2026, 10:00");
    expect(row).toHaveTextContent("Due by 20 Dec 2026, 10:00");
    expect(row).toHaveTextContent("Personal number Z99999999Z");
    expect(row).toHaveTextContent("Rruga Test 2, Durres, AL");
    expect(row).toHaveTextContent("ALL 1,962.40");
    expect(row).toHaveTextContent("€20 at 98.12 lek per euro (Bank of Albania, 17 Dec 2026)");
    expect(row).toHaveTextContent("Card payment");
    expect(within(row).getByText("Due")).toBeInTheDocument();
    expect(within(screen.getByTestId("invoice-row-c-3")).getByText("Overdue")).toBeInTheDocument();
    expect(screen.getByTestId("invoice-row-c-3")).toHaveTextContent(/no business details yet/i);
  });

  it("says when there is nothing to invoice", async () => {
    response = { items: [], counts: { due: 0, overdue: 0, issued: 0, notNeeded: 0 } };
    renderPage();
    expect(await screen.findByText("Nothing to invoice.")).toBeInTheDocument();
  });

  it("filters by status and month, kept in the address", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByTestId("invoice-row-c-1");

    await user.selectOptions(screen.getByLabelText("Status"), "Issued");
    await waitFor(() => expect(lastParams?.get("status")).toBe("Issued"));
    expect(screen.getByTestId("search")).toHaveTextContent("status=Issued");

    await user.selectOptions(screen.getByLabelText("Status"), "all");
    await waitFor(() => expect(lastParams?.has("status")).toBe(false));
  });

  it("reads a month from the address", async () => {
    renderPage("/platform/invoices?month=2026-11&status=Overdue");
    await screen.findByTestId("invoice-row-c-1");
    expect(lastParams?.get("month")).toBe("2026-11");
    expect(lastParams?.get("status")).toBe("Overdue");
  });

  it("copies the row for SelfCare", async () => {
    const user = userEvent.setup();
    renderPage();
    const row = await screen.findByTestId("invoice-row-c-1");

    await user.click(within(row).getByRole("button", { name: /copy for selfcare/i }));

    // userEvent.setup() provides the clipboard; read back what the button wrote.
    const copied = await navigator.clipboard.readText();
    expect(copied).toContain("Personal number Z99999999Z");
    expect(copied).toMatch(/Amount: ALL 1,962\.40/);
    expect(toast.success).toHaveBeenCalledWith("Copied for SelfCare.");
  });

  it("records an NIVF: a malformed one is refused on the field, a good one is sent with the issue date", async () => {
    const user = userEvent.setup();
    renderPage();
    const row = await screen.findByTestId("invoice-row-c-1");

    await user.click(within(row).getByRole("button", { name: /^record nivf$/i }));
    const form = screen.getByTestId("nivf-form");
    await user.type(within(form).getByLabelText("NIVF"), "abc");
    await user.click(within(form).getByRole("button", { name: /^record nivf$/i }));
    expect(within(form).getByLabelText("NIVF")).toHaveAttribute("aria-invalid", "true");
    expect(within(form).getByLabelText("NIVF")).toHaveAccessibleDescription(/8 to 64 letters, digits or hyphens/);
    expect(posted).toHaveLength(0);

    await user.clear(within(form).getByLabelText("NIVF"));
    await user.type(within(form).getByLabelText("NIVF"), "0a1b2c3d-1111-2222-3333-444455556666");
    await user.clear(within(form).getByLabelText("Issue date"));
    await user.type(within(form).getByLabelText("Issue date"), "2026-12-18");
    await user.click(within(form).getByRole("button", { name: /^record nivf$/i }));

    await waitFor(() => expect(posted).toHaveLength(1));
    expect(posted[0].url).toBe(`${API}/platform/invoices-to-issue/Charge/c-1/nivf`);
    expect(posted[0].body).toEqual({ nivf: "0a1b2c3d-1111-2222-3333-444455556666", issuedOn: "2026-12-18" });
    expect(toast.success).toHaveBeenCalledWith("NIVF recorded: the invoice is issued.");
  });

  it("keeps the form and says why when the server refuses", async () => {
    server.use(http.post(`${API}/platform/invoices-to-issue/:kind/:id/nivf`, () =>
      HttpResponse.json({ status: 422, message: "The issue date can't be before the payment was received." }, { status: 422 })));
    const user = userEvent.setup();
    renderPage();
    const row = await screen.findByTestId("invoice-row-c-1");

    await user.click(within(row).getByRole("button", { name: /^record nivf$/i }));
    await user.type(screen.getByLabelText("NIVF"), "0a1b2c3d-1111");
    await user.click(within(screen.getByTestId("nivf-form")).getByRole("button", { name: /^record nivf$/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent("The issue date can't be before the payment was received.");
    expect(screen.getByLabelText("NIVF")).toHaveValue("0a1b2c3d-1111");
  });

  it("an issued row edits its NIVF with PUT", async () => {
    response = {
      items: [{ ...DUE, status: "Issued", nivf: "0a1b2c3d-1111", issuedOn: "2026-12-18",
        buyer: { ...DUE.buyer, fromIssuedRecord: true, personalNumber: null } }],
      counts: { due: 0, overdue: 0, issued: 1, notNeeded: 0 },
    };
    const user = userEvent.setup();
    renderPage("/platform/invoices?status=Issued");
    const row = await screen.findByTestId("invoice-row-c-1");
    expect(row).toHaveTextContent("NIVF 0a1b2c3d-1111");
    expect(row).toHaveTextContent("Issued 18 Dec 2026");
    expect(row).toHaveTextContent("Personal number ending 99Z");

    await user.click(within(row).getByRole("button", { name: /edit nivf/i }));
    expect(screen.getByLabelText("NIVF")).toHaveValue("0a1b2c3d-1111");
    await user.clear(screen.getByLabelText("NIVF"));
    await user.type(screen.getByLabelText("NIVF"), "ffffffff-0000");
    await user.click(screen.getByRole("button", { name: /save nivf/i }));

    await waitFor(() => expect(posted).toEqual([{
      url: `${API}/platform/invoices-to-issue/Charge/c-1/nivf`, method: "PUT", body: { nivf: "ffffffff-0000", issuedOn: "2026-12-18" },
    }]));
  });

  it("a test studio's row is not needed by default and can be switched to needing an invoice; any open row can be marked not needed", async () => {
    response = { items: [TEST_ROW, DUE], counts: COUNTS };
    const user = userEvent.setup();
    renderPage("/platform/invoices?status=all");

    const test = await screen.findByTestId("invoice-row-c-2");
    expect(test).toHaveTextContent("Test studio");
    expect(within(test).getByText("Not needed")).toBeInTheDocument();
    await user.click(within(test).getByRole("button", { name: /needs an invoice/i }));
    await waitFor(() => expect(posted[0]).toEqual({
      url: `${API}/platform/invoices-to-issue/Charge/c-2/needed`, method: "PUT", body: { needed: true, reason: null },
    }));

    await user.click(within(screen.getByTestId("invoice-row-c-1")).getByRole("button", { name: /^not needed$/i }));
    await user.type(screen.getByLabelText(/why no invoice is needed/i), "Paid twice by mistake");
    await user.click(screen.getByRole("button", { name: /mark not needed/i }));
    await waitFor(() => expect(posted[1]).toEqual({
      url: `${API}/platform/invoices-to-issue/Charge/c-1/needed`, method: "PUT", body: { needed: false, reason: "Paid twice by mistake" },
    }));
  });

  // RUN18 add-on (CASH-INVOICE-TIMING): a cash activation is due at once, a transfer in 72 hours.
  it("a cash activation says its invoice is due now; a bank transfer says 72 hours", async () => {
    const CASH: InvoiceToIssue = {
      ...DUE, kind: "ManualActivation", sourceId: "m-1", paymentMethod: "Cash", status: "Overdue",
      receivedAt: "2026-12-17T09:00:00Z", dueBy: "2026-12-17T09:00:00Z",
    };
    const TRANSFER: InvoiceToIssue = { ...DUE, kind: "ManualActivation", sourceId: "m-2", paymentMethod: "BankTransfer" };
    response = { items: [CASH, TRANSFER], counts: COUNTS };
    renderPage();

    const cash = await screen.findByTestId("invoice-row-m-1");
    expect(cash).toHaveTextContent("Cash activation");
    expect(cash).toHaveTextContent("Cash invoice: issue now, at the moment of payment");
    expect(cash).toHaveTextContent("Due by 17 Dec 2026, 10:00");
    const transfer = screen.getByTestId("invoice-row-m-2");
    expect(transfer).toHaveTextContent("Bank-transfer activation");
    expect(transfer).toHaveTextContent("Paid by bank transfer: issue within 72 hours of receipt");
  });

  it("says when the list can't be loaded, with Try again", async () => {
    server.use(http.get(`${API}/platform/invoices-to-issue`, () => HttpResponse.json({}, { status: 500 })));
    renderPage();
    expect(await screen.findByRole("alert")).toHaveTextContent(/failed to load the invoices to issue/i);
    expect(screen.getByRole("button", { name: /try again/i })).toBeInTheDocument();
  });
});
