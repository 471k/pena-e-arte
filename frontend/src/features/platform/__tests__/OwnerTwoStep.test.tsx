import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { OwnerTwoStep } from "@/features/platform/components/OwnerTwoStep";
import type { OwnerTwoStepResponse } from "@/features/platform/platform.types";

// AUTH-SECOND-STEP: an admin lets an owner back in who lost the phone and the recovery codes.

const TURN_OFF = "http://localhost/api/v1/platform/studios/s1/owner-two-step/turn-off";
// "On since" is a day in the reader's zone: noon there, whatever zone the tests run in
const SINCE: string = new Date(2026, 11, 20, 12).toISOString();
const ON: OwnerTwoStepResponse = { on: true, since: SINCE, canTurnOff: true };
let sent: unknown[] = [];

const server = setupServer(
  http.post(TURN_OFF, async ({ request }) => {
    sent.push(await request.json());
    return new HttpResponse(null, { status: 204 });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { sent = []; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function open(state: OwnerTwoStepResponse) {
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  const onTurnedOff = vi.fn();
  render(<Provider store={store}><OwnerTwoStep studioId="s1" state={state} onTurnedOff={onTurnedOff} /></Provider>);
  return { user: userEvent.setup(), onTurnedOff };
}

const opener = () => screen.queryByRole("button", { name: "Switch off for the owner" });
const line = () => screen.getByText("Two-step sign-in:").parentElement;

describe("the owner's two-step sign-in", () => {
  it("asks for a reason, sends it and says that it is done", async () => {
    const { user, onTurnedOff } = open(ON);
    expect(line()).toHaveTextContent("Two-step sign-in: on since 20 Dec 2026");

    await user.click(opener()!);
    const reason = screen.getByRole("textbox", { name: "Reason" });
    expect(reason).toHaveFocus();
    expect(reason).toHaveAccessibleDescription("It goes into the audit log. No names or phone numbers.");
    await user.type(reason, "  no ");
    await user.click(screen.getByRole("button", { name: "Switch off" }));
    expect(screen.getByRole("alert")).toHaveTextContent("Say why, in at least 5 characters.");
    expect(reason).toHaveFocus();
    expect(sent).toEqual([]);

    await user.clear(reason);
    await user.type(reason, "Called the studio back ");
    await user.click(screen.getByRole("button", { name: "Switch off" }));
    await waitFor(() => expect(onTurnedOff).toHaveBeenCalledTimes(1));
    expect(sent).toEqual([{ reason: "Called the studio back" }]);
    expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
  });

  it("keeps the reason when the server refuses, and gives the keyboard back when it is cancelled", async () => {
    server.use(http.post(TURN_OFF, () =>
      HttpResponse.json({ status: 422, message: "Two-step sign-in isn't on for this owner." }, { status: 422 })));
    const { user, onTurnedOff } = open(ON);
    await user.click(opener()!);
    await user.type(screen.getByRole("textbox"), "Lost phone");
    await user.click(screen.getByRole("button", { name: "Switch off" }));

    expect(await screen.findByRole("alert")).toHaveTextContent("Two-step sign-in isn't on for this owner.");
    expect(screen.getByRole("textbox")).toHaveValue("Lost phone");
    expect(onTurnedOff).not.toHaveBeenCalled();

    await user.click(screen.getByRole("button", { name: "Cancel" }));
    expect(opener()).toHaveFocus();
    await user.click(opener()!);
    expect(screen.getByRole("textbox")).toHaveValue("");
  });

  it("offers nothing while it is off, or for an owner who is an admin too", () => {
    open({ on: false, since: null, canTurnOff: false });
    expect(line()).toHaveTextContent("Two-step sign-in: off");
    expect(opener()).not.toBeInTheDocument();

    cleanup();
    open({ ...ON, canTurnOff: false });
    expect(line()).toHaveTextContent("on since 20 Dec 2026");
    expect(opener()).not.toBeInTheDocument();
    expect(screen.getByText("This owner is a platform admin too, so it can't be switched off here.")).toBeInTheDocument();
  });
});
