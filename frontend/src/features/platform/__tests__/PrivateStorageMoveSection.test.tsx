import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { DataMaintenanceCard } from "@/features/platform/components/DataMaintenanceCard";
import type { StorageMoveResponse } from "@/features/platform/platform.types";

const URL = "http://localhost/api/v1/platform/storage/move-to-private";

const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

const counts = (over: Partial<StorageMoveResponse>): StorageMoveResponse => ({
  step: 1, mode: "DryRun", rows: 4, files: 3, copied: 3, alreadyCopied: 0, missing: 0, keptPublic: 0, rowsUpdated: 4,
  publicCopiesDeleted: 3, orphans: 0, bytes: 900, stoppedBecause: null, kinds: [], ...over,
});

function setup(answer: (mode: string) => Partial<StorageMoveResponse>) {
  const sent: unknown[] = [];
  server.use(http.post(URL, async ({ request }) => {
    const body = await request.json() as { step: number; mode: "DryRun" | "Move" };
    sent.push(body);
    return HttpResponse.json(counts({ step: body.step, mode: body.mode, ...answer(body.mode) }));
  }));
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  render(<Provider store={store}><MemoryRouter><DataMaintenanceCard /></MemoryRouter></Provider>);
  return sent;
}

describe("PrivateStorageMoveSection", () => {
  it("offers Move only after a check found files, and asks before moving", async () => {
    const user = userEvent.setup();
    const sent = setup(() => ({}));
    expect(screen.queryByRole("button", { name: "Move: Client files" })).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Check: Client files" }));
    expect(await screen.findByText("3 files to move, named by 4 records.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Move: Client files" }));
    expect(sent).toEqual([{ step: 1, mode: "DryRun" }]);

    await user.click(screen.getByRole("button", { name: "Confirm" }));
    expect(await screen.findByText("3 files moved and checked, 3 public copies deleted.")).toBeInTheDocument();
    expect(sent).toEqual([{ step: 1, mode: "DryRun" }, { step: 1, mode: "Move" }]);
    expect(screen.getByRole("link", { name: /view in the audit log/i }))
      .toHaveAttribute("href", "/platform/audit-log?action=Platform.FilesMovedToPrivateStorage");
    // A finished move needs a new check before another one.
    expect(screen.queryByRole("button", { name: "Move: Client files" })).not.toBeInTheDocument();
  });

  it("says when there is nothing to move, and names files that can't be found", async () => {
    const user = userEvent.setup();
    setup(() => ({ files: 2, missing: 2, rowsUpdated: 0 }));

    await user.click(screen.getByRole("button", { name: "Check: Designs, feedback and reports" }));

    expect(await screen.findByText("Nothing to move. 2 files can't be found in storage; their records stay as they are."))
      .toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^move:/i })).not.toBeInTheDocument();
  });

  it("shows why a run stopped, as an alert, with no Move button", async () => {
    const user = userEvent.setup();
    setup(() => ({ stoppedBecause: "A copy doesn't match its original (kind consent). Nothing was deleted after it." }));

    await user.click(screen.getByRole("button", { name: "Check: Client files" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Stopped: A copy doesn't match its original");
    expect(screen.queryByRole("button", { name: "Move: Client files" })).not.toBeInTheDocument();
  });

  it("a failed request leaves no result behind", async () => {
    const user = userEvent.setup();
    setup(() => ({}));
    await user.click(screen.getByRole("button", { name: "Check: Client files" }));
    await screen.findByText(/3 files to move/);
    server.use(http.post(URL, () => HttpResponse.json({ error: "x" }, { status: 500 })));

    await user.click(screen.getByRole("button", { name: "Check: Client files" }));

    await expect.poll(() => screen.queryByText(/3 files to move/)).toBeNull();
    expect(screen.queryByRole("button", { name: "Move: Client files" })).not.toBeInTheDocument();
  });
});
